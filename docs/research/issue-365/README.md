# Issue #365: the sun's shadows flicker on the globe's polar cap

In demo-surface, whole triangles of Earth's polar cap switched between lit and shadowed from frame to frame while the
camera rose 5 mm per frame. Each triangle of the cap is a wedge 156 km long from the pole vertex to the first ring.

## Diagnosis

The cause is on the receiver's side. The G-buffer's distance came from the position that the vertex shader
interpolates across the triangle. On a triangle whose far vertices lie 156 km from the eye, that position was off by
meters. The direct pass rebuilds each pixel's point as the view ray times that distance. A point that landed beyond the
surface fell into the shadow of its own triangle. The error changed with the camera's position, so a different set of
triangles fell into shadow in each frame.

The two hypotheses of the issue:

| Hypothesis | Test | Result |
|---|---|---|
| (a) The cascade's depth of a 156 km triangle is less precise than the margin of the depth test | The cascade's stored depth against the triangle's plane at each texel's center, less Vulkan's slope bias, at 18 points and 12 frames | Rejected. The residual stays within ±0.9 mm in every frame. The cascade holds the triangle's depth correctly. |
| (b) The ray-traced part of the sun hits the globe's own triangle | The ray part (`rayLightVisibility` in `ray_hit.glsl`) lights only the hit points of the probes and the reflections. The direct pass does not use it | Rejected. The flicker shows in the direct light alone (`ReadDirectDiffuse`, screen probes off), and the fix removes it without a change to the rays. |

The numbers come from the research harness `ResearchGlobeCapShadow` (`scripts/research-globe-cap-shadow.patch`). Its
globe is `Primitives.Sphere(6371e3 - 1, 256, 128)`, as demo-surface's. Its sun stands 5, 10 or 20 degrees over the
pole's horizon. The camera rises 5 mm per frame from 2 m over the surface, 65 m from the pole, and looks at a point 8 m
ahead, as the rise camera of #364 does. The render size is 320 × 180. For each probe point, the "G-buffer error" is the
stored distance minus the distance along the pixel's ray to the triangle's plane. "Toward the sun" is that error's
component along the sun's direction: a positive value puts the point beyond the surface, seen from the sun.

| Tree | Rings | G-buffer error toward the sun, sun at 10° | Pixels whose direct light changed by more than 25 % per frame |
|---|---:|---|---|
| main 6b1535c2c | 128 | −3.5 to +4.0 m | 0 in frame 0, then 51.7, 38.7, 53.9, 35.0, 43.8, 61.9, 40.0 % |
| main 6b1535c2c | 512 | −0.83 to +0.66 m | 1.1 to 3.6 % |
| branch | 128 | under 2.3 mm at 6 to 40 m ahead; up to 0.14 m at 60 m | 0 in every frame, at 5°, 10° and 20° |
| branch | 512 | under 2.6 mm at 6 to 40 m ahead; up to 0.01 m at 60 m | 0 in every frame |

On main, the points with an error of more than about 1.3 m toward the sun had no direct light, and the others were lit.
The boundary lies between 1.2 and 1.4 m and changes from point to point. A mesh with four times the rings cut the error by about five times and the flicker by more than ten times, so the error
grows with the triangle's size. With a camera whose position did not change, nothing changed between frames.

At 60 m ahead, the branch's error toward the sun reaches 0.14 m with 128 rings and 0.01 m with 512 rings. Main has the
same value at that point (0.144 m at "ahead 60, side 4" in frame 0 of the 128-ring dumps, 0.0098 m in the 512-ring
dumps). So the fix does not cause this rest, and it shrinks with the triangle's size. This record did not find its source. At
that point the view ray meets the ground at about 2 degrees, so a move of the sample by 1/70 of a pixel changes the
ray's distance to the ground by about 0.14 m. The rest is far under the cascade's slope bias, and no pixel there is in shadow.

The dumps: `dump-main-rings128-el10.txt`, `dump-main-rings512-el10.txt`, `dump-fix-rings128-el5.txt`,
`dump-fix-rings128-el10.txt`, `dump-fix-rings128-el20.txt` and `dump-fix-rings512-el10.txt`.

## The fix

`gbuffer.frag` takes the pixel's point from the rasterizer: the view ray through the pixel's sample,
`viewRayThrough(gl_FragCoord.xy)`, times the view depth, `1 / gl_FragCoord.w`. The inverse view depth is affine on the
screen for a flat triangle, so the rasterizer interpolates it exactly up to float rounding, whatever the triangle's
size. Every depth range has w = −z (`DepthRanges.Projection`), and the jitter moves only clip x and y, so the point
lies on the same ray through the same jittered sample that the direct pass rebuilds it on. The pass draws nothing new,
and the shadow pass stays depth-only. The fix holds for any large, coarse mesh. It has no data and no rule for the globe.

## The film test

`ShadowTests.TheSunsLightOnALargeCoarseMeshStaysStillWhileTheCameraRisesSlowly` renders the harness's scene for 12
frames and measures the lower half of the view, which sees only the globe. Both shares must stay under 0.5 % in every
frame: the pixels whose direct light is under half the lit level, and the pixels whose direct light changed by more than
a quarter of the lit level from the frame before.

| Tree | Pixels in shadow per frame | Pixels changed from the frame before |
|---|---|---|
| main 6b1535c2c | 35.88, 14.16, 35.76, 34.08, 33.90, 35.96, 50.63, 18.40, 38.75, 45.98, 41.74, 2.52 % | 51.60, 37.02, 51.48, 32.74, 43.00, 55.03, 38.70, 25.12, 70.33, 71.09, 47.15 % |
| branch | 0.00 % in every frame | 0.00 % in every frame |

`film-test-main.log` holds main's failure, and `film-test-branch.txt` the branch's report.

## The films

All films come from the published demo of each tree, with the rise camera of #364 applied to both
(`docs/research/issue-97/scripts/rise-camera.patch` and `rise.json` on the branch `issue-97-ground-anchor`, b941fefcd).
`scripts/film.sh` films the rise.

- `slow-rise-main-left-branch-right.mp4`: the slow rise, main left, the branch right, at game speed (30 frames per
  second). On main the wedges and stripes of shadow on the globe change in almost every frame. On the branch the globe
  stays still. The branch's whole frame is darker by about 14 %. The auto exposure no longer sees main's black wedges:
  the slab's lit top is 134 levels on the branch and 156 on main.
- The boarding (`docs/research/issue-237/boarding.json --exposure -5.043`, 180 frames at 1920 × 1080) differs from
  main by 0.62 levels on average. The worst frame, 44, has 0.74 % of pixels over 8 levels. Its full-size difference
  image shows no moved shadow edge and no new acne. The differences are the screen probes' block noise, which takes a
  new pattern on the door's jambs and the person's sides. Their mean is −0.02 levels.
- The deck (`scripts/temporal-upscale-timing.json --size 1920x1080 --exposure -0.04`, 120 frames) differs from main by
  0.22 levels on average. The worst frame, 14, has 0.11 % of pixels over 8 levels, and 99 % of pixels lie within 2.7
  levels. The difference is the same re-rolled probe noise.

## #364's anchored mesh

#364 makes the globe's vertices relative to a point near the eye. The far vertices of a cap triangle stay 156 km away,
so the interpolated position keeps an error of the same kind, and the issue saw the same flicker on that branch. The
fix does not read the interpolated position, so the anchor does not change its result. This record did not run the
fix on #364's branch.

## The Rendering suite

The whole Rendering suite in Checked, on aleph through the shared GPU lock:

| Tree | Total | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| main 6b1535c2c | 4012 | 4001 | 0 | 11 |
| branch ce145a643 | 4013 | 4002 | 0 | 11 |

The one more test is the film test. The suite's shadow tests pass unchanged, among them a thin caster
(`GroundJustBelowAThinCasterUnderAHighSunIsInItsShadow`), a closed box (`BoxCastsAShadowOnTheGroundAndTheEclipseTermStillApplies`),
lit ground without acne (`LitGroundHasNoAcne`) and a roof's edge (`AWallsSideFaceUnderARoofsEdgeTakesNoSunlightWhereverTheEdgeStandsWithinItsTexel`).

## Thin, closed and convex casters

The suite has no curved convex caster whose own lit side faces the sun. So a research dump
(`scripts/ShadowTests.ResearchCasters.cs.txt`, a partial class of `ShadowTests`) rendered the direct light of one scene
on main and on the branch at 960 × 540: a sphere on the ground, a turned box, a 2 cm plate 0.3 m over the ground, a 2 cm
post and a tilted 2 cm slab, under suns at 8, 25, 50 and 80 degrees. `scripts/casters_cmp.py` compared the two trees
pixel by pixel (`casters-main-vs-branch.txt`, `casters-sun25-main-branch-diff.png`: main, branch, and the difference
amplified ten times around mid gray).

| Sun | Pixels whose shadow state flips | Pixels whose light changed by more than 5 % | Largest change, of the lit level |
|---:|---:|---:|---:|
| 8° | 0.001 % | 0 | 2.4 % |
| 25° | 0.001 % | 0 | 0.4 % |
| 50° | 0 | 0 | 0.4 % |
| 80° | 0 | 0 | 0.4 % |

A flip is a pixel under half the lit level on one tree and over it on the other. The few flipped pixels lie within 2.4 % of half the lit
level, so their light hardly moved.

## Cost

An interleaved deck A/B against main (`tools/ab-timing/ab_run.sh`, `scripts/temporal-upscale-timing.json` at
1920 × 1080, which draws at the 2/3 render scale), 5 runs each, on aleph under the exclusive GPU lock (`ab-deck.txt`):

| Tree | Median GPU frame span without the capture pass | Runs |
|---|---:|---|
| main 6b1535c2c | 8.679 ms | 8.571 to 8.776 ms |
| branch ce145a643 | 8.611 ms | 8.603 to 8.700 ms |

The branch is −0.068 ms against main, and the runs overlap: within the noise. The back-face pass went from 0.205 to
0.189 ms, because its vertex shaders no longer pass the position. A first A/B on 6061b8bf5, before the review's fix of
the back-face pass, gave −0.011 ms (8.619 against 8.630 ms), and the G-buffer pass went from 0.529 to 0.527 ms.

## The review's fix

The review found that the back-face pass compared its fragments' distance, still from the interpolated position, with
the G-buffer's inside a band of 10⁻⁴. On a large two-sided triangle, the two could fall out of the band. Both passes
now take the point from `mainViewPoint` (`main_view_point.glsl`). The films and the A/B above were taken again on the
final head ce145a643. Its boarding and deck films differ from main as the first head's did (0.622 and 0.224 levels on
average), and its slow rise differs from the first head's by 0.016 levels on average.

## After the merge of main 661ae5f06 (#364's anchored globe)

The branch merged main 661ae5f06, which holds #364: the globe is an anchored mesh. Then the transparent pass's glass,
fringes and puffs moved to `mainViewPoint` too, so every fragment shader of the main view takes its point from the
rasterizer. The passes of other views, the environment maps' faces and the impostors' captures, keep the interpolated
position. All evidence below is on that tree, against main 661ae5f06.

- The anchor does not remove the fault. On main 661ae5f06 the cap still shows the wedges and the acne stripes, and they
  change from frame to frame. `slow-rise-main-left-branch-right.mp4` and `rise-frame60-main-left-branch-right.png`
  now come from main 661ae5f06 (left) and the merged branch (right). The globe on the branch stays still.
- The film test and `PlanetGroundPlaceTests` (12 tests) pass on the branch. `PlanetGroundPlaceTests` passes on main
  too.
- The Rendering suite in Checked: main 661ae5f06 4018 total, 4007 passed, 0 failed, 11 skipped. The branch 4019
  total, 4008 passed, 0 failed, 11 skipped. The one more test is the film test.
- The boarding and deck films against main 661ae5f06 differ as before: 0.637 and 0.224 levels on average, at most
  0.53 % and 0.11 % of a frame's pixels over 8 levels. The worst boarding frame, 31, shows only the probes' new noise
  pattern (mean +0.08 levels). The forward passes' change moves no reference image beyond the probes' noise.

Two deck A/B sessions against main 661ae5f06, 5 runs each, under the exclusive lock with the 1-minute load under 6 at
the start (`ab-deck-merged-1.txt`, `ab-deck-merged-2.txt`):

| Session | Main median (spread of runs) | Branch median (spread of runs) | Branch against main |
|---|---:|---:|---:|
| 1 (load 5.0 to 7.1) | 8.615 ms (0.057) | 8.634 ms (0.049) | +0.020 ms, runs overlap |
| 2 (load 2.6 to 5.5) | 8.632 ms (0.053) | 8.609 ms (0.057) | −0.023 ms, runs overlap |
| Both, 10 runs each | 8.628 ms | 8.624 ms | −0.004 ms |

The medians of the earlier sessions, on 6b1535c2c's main, were −0.011 and −0.068 ms. So the cost is within the noise.
Two passes move the same way in every session: the back-face pass is 0.016 ms cheaper, because its vertex shaders no
longer pass the position, and the surface test is 0.007 ms dearer. The surface test makes the same decisions on both
trees: `scripts/ShadowTests.ResearchSurfaceTest.cs.txt` walks a camera past the casters under the upscaler's jitter at
2/3 scale for 24 frames, and the shares of its pass bits and of its pixel-place passes are the same to the last digit
on main and on the branch (`surface-test-shares-main-and-branch.txt`). This record did not find the cause of the
surface test's 0.007 ms.
