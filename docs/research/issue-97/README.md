# Issue #97: the anchored ground, measured

This folder holds the measurements of the anchored meshes of #97 (ARCHITECTURE.md, "Anchored meshes"). All runs were on aleph (Ryzen 9 9950X, RX 9060 XT with RADV) on 2026-12-13, with the branch `issue-97-ground-anchor` against main 0f2219703. The timed trees had uncommitted changes on that commit, so `timing/trees-*.txt` names the same commit for each side. The main tree was a clean checkout of 0f2219703.

## The ground's place: `PlanetGroundPlaceTests`

The tests in `tests/Tertius.Host.Tests/PlanetGroundPlaceTests.cs` draw a ground whose vertices lie about 6,371 km from its origin, and a camera 10 m above it. Each test reads the distance target at the middle pixel and compares the drawn ground with the point where the pixel's ray meets the mesh's triangles, in doubles. The sites are the pole of the body and a site off the axes, where all three components of the ground's place are millions of meters.

| Test | Main 0f2219703 | Branch |
|---|---|---|
| A slow rise of 1 m in 5 cm steps, square | A sawtooth of ±250 mm with a period of 0.5 m at the pole. Up to −414 mm off the axes | Within 0.1 mm at both sites |
| Moves of 1, 10 and 500 mm, square | Up to 1 mm at the pole (the ground rides with the camera) and 35.9 mm off the axes | Within 0.1 mm at both sites |
| The same moves, globe (`Primitives.Sphere(R − 1, 256, 128)`) | 1 mm at the pole and 34.1 mm off the axes | Within 0.1 mm at the pole. 0.13 mm off the axes |
| A rebase: the anchor of an eye 2,000 m away, against the anchor below the eye | No anchor | Within 0.1 mm for the square at both sites and the globe at the pole. 0.35 mm for the globe off the axes, where the eye lies 246 m above the triangle under it and keeps the anchor of the eye 2,100 m away, so the run compares the anchors of two eyes 4.1 km apart |

`TheGroundsMotionStaysTrueThroughARebaseOfItsMesh` flies the camera 2.4 km along a ground at the site off the axes, through a rebase in frame 52. It compares the motion target at three pixels in each frame with two controls: the same flight above the same triangle, moved near the world's origin, where the mesh has no anchor. The planet matched a control within one or two half-float steps (0.016 to 0.031 px) in every frame, the rebase frame included, except frame 56, four frames after the rebase. There it was 0.06 px from the nearer control and 0.16 px from the other. In that frame both controls left the motion of their neighboring frames, while the planet's did not. The cause was not found. The test holds the motion to a tenth of a pixel. An earlier form of the test, against the motion computed from the oracle point, failed on main by 0.27 px.

`TheRaySceneAndTheShadowsSeeTheGroundWhereTheViewDrawsItThroughARebase` flies the same path over the triangle and a wall beside it, 8 m high at one end and 30 m at the other, with the screen probes on and a star that shades the ground behind the wall. It compares the direct light of each pixel and the probe rays that hit within 100 m with the same two controls. The direct light differed from a control's in at most 0.3% of the pixels. The probe rays of two runs do not pair up one by one: the two controls gave different hit distances, over 1 cm apart, for up to half of the rays that hit. Their count and mean hit distance agree, so the test compares those. The planet matched a control in 56 of the 59 frames, and in the other three a probe fell on the wall in one run and on the floor in the other. Three faults each failed the test: a ray scene that places the mesh from its origin (no hits), shadow casters without the anchor (28% of the pixels differ), and a ray scene that keeps the bottom level built before the rebase (hit counts doubled from frame 52 on).

Two faults of the test itself were found on the way:

1. A square cast at 6,371 km has corners rounded by up to 0.25 m, so its two triangles meet at a crease. After the camera passed it, the planet's and the control's motion differed by up to 0.19 px. The test therefore uses one long triangle, which is flat whatever the rounding.
2. A control built from the exact plane, and not from the planet's float corners, had a motion 0.03 to 0.06 px from the planet's in every frame, because the rounded corners tilt the planet's plane.

The globe off the axes is the one case over 0.1 mm. Its triangles are 156 km wide, and off the axes the eye lies inside one, with its corners about 100 km away. The vertex stage adds a corner's float place to the translation, so the corner's place relative to the eye rounds anew at the scale of 100 km, where half a float step is 3.9 mm. The test holds that case to 0.5 mm. At 10 m, 0.5 mm is a tenth of a pixel of a 1920-pixel image with a field of view of 60 degrees. Only a finer mesh near the eye would remove it.

## The cost

Interleaved A/B runs (`tools/ab-timing/ab_run.sh`), 5 runs per tree, 1920 × 1080 output at the headless render scale of 2/3, 120 frames each, on aleph's RX 9060 XT with the GPU lock alone. The scripts are in `scripts/`. The reports are in `timing/`.

On the final head, 0e9dcff30, against main 6b1535c2c (`timing/deck-final.txt`, `timing/surface-final.txt`):

| Scene (script) | Main, median of the 5 run medians (range) | Branch (range) | Branch against main |
|---|---|---|---|
| Deck (`time-deck.json`) | 8.904 ms (8.874 to 8.927) | 8.909 ms (8.870 to 8.936) | +0.005 ms |
| Surface, apron camera (`time-surface.json`) | 9.375 ms (9.366 to 9.401) | 9.353 ms (9.343 to 9.360) | −0.022 ms |

A first deck take ran while other work held aleph's load between 14 and 21, and three of its ten runs had a 95th percentile above 13 ms. The deck take above ran at a load between 2.7 and 4.7.

The earlier takes below come from the branch before its merges of main:

| Scene (script) | Main, median GPU frame span | Branch | Branch against main |
|---|---|---|---|
| Deck (`time-deck.json`) | 13.451 ms | 13.266 ms | −0.185 ms (−1.4%), within the noise |
| Exit cabin (`time-cabin.json`) | 14.761 ms | 14.637 ms | −0.124 ms (−0.8%), within the noise |
| Surface, apron camera (`time-surface.json`) | 9.134 ms | 9.117 ms | −0.017 ms (−0.2%), within the noise |

The cost of a rebase frame comes from a third tree with `scripts/force-rebase.patch`. That patch rebases the globe whenever a rebase may happen, every second frame, to an anchor that alternates by 1 mm. So the ray scene builds the globe's bottom level again at each rebase. In the surface scene that tree took 10.084 ms against main's 9.134 ms, +0.950 ms, and every run differed. The pass "ray scene: bottom levels" grew from 0.211 ms to 0.908 ms. Spread over every second frame, a frame that rebases costs about 1.9 ms more GPU time.

The same patch prints the CPU time of each rebase (380 rebases over the 5 runs):

| Step | Median | 95th percentile | Most |
|---|---|---|---|
| `GeometryStore.FollowEye`, with the search for the nearest point and the rebase | 34 µs | 85 µs | 295 µs |
| `GeometryStore.RecordRebases`, which writes the globe's 33,153 shifted vertices into staging memory | 179 µs | 512 µs | 4.1 ms |

A first version allocated a new array of the shifted vertices at each rebase. Its median CPU time was 0.88 ms, with a most of 65 ms, so the branch writes the shifted vertices straight into staging memory.

Near the ground, a rebase comes after 2,048 m of travel. Higher up, the reach grows with the height, so a camera in orbit rebases almost never.

## The slow rise in the demo

`scripts/rise-camera.patch` adds a camera `rise-camera` to demo-surface. It rises 1 m in steps of 5 mm per tick, 8 m off the slab's +Z side, and looks at the side, where the globe meets the slab. `scripts/rise.json` films it. `slow-rise-main-left-branch-right.mp4` shows main on the left and the branch on the right, at game speed, each at its own exposure.

Two results:

1. The sawtooth of main does not show at the slab's side. The globe is a celestial instance, and the slab draws over it even when the globe's drawn place rises above the slab's bottom. The edge between the slab's side and the globe stays on the same pixel row in both films.
2. On both sides, the shadows on the globe beyond the slab change from frame to frame. Whole triangles of the globe's polar cap, wedges 156 km long, switch between lit and shadowed. Main and the branch show the same change, so the anchor does not cause it. It is a separate fault.

## The globe off the axes

`scripts/globe-camera.patch` adds a camera `globe-camera` to demo-surface. It stands 10 m above the globe's triangle at a site about 2,600 km from the pad, off the mesh's axes, so all three components of the site's place are millions of meters. From tick 60 to tick 260 it rises 10 mm a tick, 2 m in all, and looks 15 degrees below the horizon. The patch also stands four red posts, 2 m tall, on the triangle in front of the camera. A post is a small mesh placed in doubles, so a jump of the ground shows as a post that sinks into the ground or floats above it. `scripts/globe-no-shadow.patch` turns off the globe's shadow casting in both trees. Without it, the globe's own shadow covers the ground near the eye in large soft patches that move from frame to frame, on main and on the branch alike (#365). `scripts/globe.json` films 210 frames.

`globe-off-axes-main-left-branch-right.mp4` shows main on the left and the branch on the right, at game speed. `scripts/post-height.py` measures, in each frame, the visible height in pixels of the nearest post, 20 m from the camera. `scripts/post-height-chart.py` draws `globe-off-axes-post-height.png` from it.

![The nearest post's visible height in each frame, main and branch](globe-off-axes-post-height.png)

On main the ground rises round the post, so the post's visible height falls from about 58 to 50 pixels over about 55 frames. Then the ground snaps back and the post is whole again, at frames 7, 61, 117 and 171. Eight pixels of a 58-pixel post are about 0.28 m. On the branch the height stays between 55 and 59 pixels, and it falls slowly as the camera rises and the post moves down the screen.
