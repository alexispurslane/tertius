# The movers' bundle (#191)

How moving objects block light in the light volume. The design is in ARCHITECTURE.md ("The movers' bundle") and in `volume_movers.glsl`. This folder holds the measurements.

Terms:

- A tap is the line between two neighbor cells along which light goes from one to the other.
- A mover is a surface of an instance that moves or deforms in the frame. Since "Which things are movers" below, it is also a surface of a thing that can move on its own and lies still.
- "Main" is 3e0aa5bc3, and "base" is c2fd558e8, the branch before this change. "New" is the base with the bundle of 8 lines.
- A level is one step of the 255 of a screen channel.

## Silhouettes

The light that a moving body takes out of a uniform field, over the body's silhouette. 1 is right. Each row is the mean over 16 random places and, in parentheses, the lowest and highest place. Sizes are in cells of the 1 m grid.

| Body | Base | 16 lines | 8 lines |
|---|---|---|---|
| Card 0.5 | 2.82 (0.00 to 6.07) | 1.05 (0.84 to 1.47) | 1.02 (0.54 to 1.67) |
| Card 0.9 | 2.19 (1.11 to 4.89) | 1.08 (0.92 to 1.36) | 1.08 (0.83 to 1.38) |
| Cube 0.4 | 2.50 (0.10 to 6.15) | 1.06 (0.87 to 1.49) | 1.07 (0.66 to 1.47) |
| Cube 0.4, turned | 2.95 (0.43 to 6.54) | 1.17 (0.61 to 1.89) | 1.15 (0.45 to 2.02) |
| Cube 0.8 | 1.70 (1.01 to 2.78) | 1.03 (0.87 to 1.29) | 1.04 (0.85 to 1.35) |
| Sphere 0.5 | 2.32 (0.00 to 6.22) | 1.10 (0.73 to 1.54) | 1.06 (0.50 to 1.60) |
| Leg | 4.90 (0.00 to 19.14) | 1.35 (0.82 to 2.49) | 1.36 (0.63 to 2.42) |
| Person | 2.43 (0.56 to 4.35) | 1.15 (0.76 to 1.52) | 1.15 (0.80 to 1.55) |
| One-sided card | 2.98 (0.00 to 8.98) | 1.03 (0.61 to 2.26) | 0.98 (0.56 to 2.63) |

- The one-sided card seen steeply blocks 0.97 from its front and 0.97 from its back.
- A 0.4 cube that straddles a cell's center blocks 0.87 to 0.93, so no body is blocked twice there.
- A person of one size in meters blocks 1.01, 1.04 and 1.11 on the 0.25 m, 0.5 m and 1 m grids (base: 1.37, 1.63, 2.20).
- `tables/probe-compact.txt` has the 0.25 m grid too.

## Doors and emitters

- A moving door lets 0 light through in eight of the nine setups (three wall places, three grids). With the wall at 1.69 m on the 0.25 m grid, it lets 2% of the open doorway's light through.
- A moving panel, straight or turned by 25°, passes 0.000 in the steep and the diagonal directions.
- A glowing moving door lights its room like this (mean of the field, moving and at rest):

| Wall | 0.25 m grid | 0.5 m grid | 1 m grid |
|---|---|---|---|
| 2.00 m | 0.0293, 0.0294 | 0.0299, 0.0311 | 0.0219, 0.0288 |
| 1.87 m | 0.0365, 0.0324 | 0.0302, 0.0318 | 0.0276, 0.0242 |
| 1.69 m | 0.0347, 0.0324 | 0.0377, 0.0335 | 0.0369, 0.0313 |

- Glowing moving cubes send 0.90 to 1.01 of their silhouette's light, spheres 0.81 to 0.94 and legs 1.16 to 1.33.
- In a furnace, a room whose walls and bodies all glow alike, the field should be 1 everywhere. Over all the probe's moving bodies, 165,351 entries were off by more than 5% on the base, 16,937 with 16 lines and 18,100 with 8.

## The walk

#189's walk (`docs/research/issue-189/scripts/walk-126.json`) at 4.0428934 stops, 1280 × 720. The floor's largest step between two frames away from the grid's snaps, in levels:

| Film | Snap blend off | Snap blend on |
|---|---|---|
| Main (it has no blend) | 1.17 at frame 64 | |
| Base | 8.22 at frame 77 | 3.81 at frame 123 |
| New | 1.04 at frame 121 | 1.05 at frame 121 |

- 16 lines gave 1.15 at frame 121, measured before the wide fade came in.
- The right end wall fell from 4.58 at frame 123 to 1.51 at frame 62. The other regions stayed about equal. `tables/walk-steps.txt` has them all.
- `pictures/walk-main-left-new-right.mp4` is the walk at game speed. `pictures/feet.png` shows the floor under the feet at frames 20 and 75.

## Static scenes

Four random scenes of 300 bodies at rest give the same planes, taps, field points, field and lobes as the base, bit for bit. The deck still is identical in every pixel. The cabin still has a walker in view, who is a mover. There 0.04% of the pixels differ by more than 2 levels, and the largest difference is 25.

## Cost

Milliseconds of the light volume pass on aleph (RX 9060 XT, 2/3 render scale), medians of 5 interleaved runs:

| Scene | Main | Base | 8 lines | 16 lines |
|---|---|---|---|---|
| Crowd | 1.146 | 1.090 | 1.199 | 1.253 |
| Cabin | 1.454 | 1.427 | 1.625 | 1.646 |
| Deck | 1.000 | 1.042 | 1.023 | 1.019 |

- The pass is above main's by 0.053 ms in the crowd and 0.171 ms in the cabin with 8 lines. The deck's frame spans spread by up to 0.35 ms between runs, so its differences are noise.
- `tables/step-times.txt` splits the pass by step. In the crowd, the plane visibility gives 0.07 ms back, because it no longer asks the movers' planes.
- The buffer grows by 7,485,440 bytes (7.1 MiB).

## Which things are movers

The sections above used the pose rule: a thing was a mover only in a frame where its pose changed. So a crate that stopped changed its group, and its light, in one frame. The can-move rule keeps a thing that can move on its own (`RenderFlags.CanMove`) a mover while it lies still. ARCHITECTURE.md ("Which things are movers") says who sets the flag.

### A crate or a door that stops

`tools/CrateStopProbe.cs.txt` puts a crate on the floor, or a sliding door behind a doorway, in a room that only glowing panels light. So all of the light comes from the volume. The thing keeps its place, and only its previous pose says that it moves. The table gives the largest change of a 20 × 20 pixel box at 960 × 540 in the frame where it stops, in levels. Each row has 8 places: the median, then the lowest and the highest.

| Thing | Distance | Pose rule | Can-move rule |
|---|---|---|---|
| Crate 0.4 m | 1.7 m | 48.93 (15.88 to 68.25) | 0.00 in all 8 |
| Crate 0.4 m | 3.2 m | 9.94 (4.56 to 28.86) | 0.00 in all 8 |
| Crate 0.4 m | 6.2 m | 2.56 (1.06 to 5.38) | 0.00 in all 8 |
| Crate 0.8 m | 3.2 m | 13.40 (6.01 to 31.56) | 0.00 in all 8 |
| Crate 0.8 m | 6.2 m | 3.53 (1.80 to 7.03) | 0.00 in all 8 |
| Sliding door | 2.2 m | 13.78 (5.21 to 24.98) | 0.00 in all 8 |

- `pictures/crate-stops.png`, `pictures/crate-stops.mp4` (pose rule left, can-move rule right) and `pictures/door-stops.png` show the worst places.
- `pictures/crate-at-rest.png` shows the 0.4 m crate at rest under both rules, each at the place that changed most. Its settled shade is now the shade that it has while it moves. At 1.7 m the dark halo is gone. At 3.2 m a faint shade beside the crate is gone too. At 6.2 m the largest change of a box is 4 levels.
- A path trace of the room (`tools/crate-path-trace.py`) gives the right shade 8 to 25 cm beside the crate. Its radiance was turned into levels with a gamma of 2.2, so the numbers are approximate. At 1.7 m, the crate at rest was off by 27 levels on average and is now off by 12. At 3.2 m, it was off by 23 and is now off by 28, too light in both cases.

### The walk and the stills

Head is 95769e67b, the branch with the face ease and the pose rule. New is 694d5f332, the same with the can-move rule. The walk's largest step between two frames away from the grid's snaps, in levels:

| Region | Head, blend on | New, blend on | Head, blend off | New, blend off |
|---|---|---|---|---|
| Floor | 1.05 at frame 121 | 1.05 at 121 | 1.05 at 121 | 1.05 at 121 |
| Left end wall | 2.05 at 110 | 2.05 at 110 | 2.04 at 110 | 2.04 at 110 |
| Right end wall | 0.99 at 34 | 0.99 at 34 | 0.89 at 18 | 0.89 at 18 |
| Left side | 6.58 at 63 | 6.58 at 63 | 6.58 at 63 | 6.58 at 63 |
| Right side | 5.72 at 61 | 5.72 at 61 | 5.72 at 61 | 5.72 at 61 |

`tables/walk-steps-can-move.txt` has the steps at the snaps too.

| Still | Pixels that differ at all | By more than 2 levels | Largest difference | Largest mean change of a 40 × 40 pixel box |
|---|---|---|---|---|
| Deck | 0 in all 90 frames | 0 | 0 | 0 |
| Exit cabin | 10.7% | 0.026% | 24 | 0.03 |
| Orbit cabin | 28.9% | 0.044% | 8 | 0.23 |

- A list of the still things that can move names every thing that changed its group. Near the exit cabin's camera these are the lift's car, its two lamps and one of its doors, at the outer grid's edge. Near the orbit cabin's camera they are the standing person whose eye is the camera, four crates of 0.4 m and the airlock's outer door.
- The orbit cabin's floor is up to 0.23 levels brighter at the bottom of the picture, near the person's feet.
- The pixels that differ by more than 2 levels are single pixels on thin edges, such as the ceiling's beams. At five times zoom, the two pictures look the same there. Why single pixels change by more than their surroundings was not traced.

### Cost

Milliseconds of the light volume pass, medians of 5 interleaved runs (`tables/timing-can-move.txt`):

| Scene | Main | Head | New | New less main |
|---|---|---|---|---|
| Crowd | 1.146 | 1.171 | 1.170 | 0.024 |
| Cabin | 1.464 | 1.581 | 1.643 | 0.179 |
| Deck | 0.991 | 0.985 | 0.981 | -0.011, noise |

The can-move rule adds 0.062 ms in the cabin, all of it in the movers' border taps (0.007 to 0.067 ms by step). The lift at the outer grid's edge is the only thing there that changed its group.

Loose things at rest, in a closed room with two light panels (`tools/DemoScenes.LooseCrates.cs.txt`):

| Room | Pass, pose rule | Pass, can-move rule | Frame |
|---|---|---|---|
| No crate | 0.963 | 0.962 | -0.001, noise |
| 20 boxes | 1.018 | 1.121 | +0.115 |
| 100 boxes | 1.111 | 1.338 | +0.380 |
| 20 round props of about 4,000 triangles | 1.087 | 1.202 | +0.118 |
| 100 round props | 1.162 | 1.475 | +0.348 |

- The last three rows are from before the merge of the face ease (43690ec80 against 8254924e2). One of the pose rule's five runs with 100 round props was an outlier at 8.2 ms. A build of another tree used the CPU during part of these runs.
- Two later series with 100 boxes had most runs at about 7 ms instead of 5 ms, in both builds. The cause is unknown, and the machine gives no GPU clock. The rule's share of the frame was 7.9% in the first series and 7.9% and 8.3% in the later two.
- With 100 boxes, the pass "leaving light" takes 0.154 ms of the frame's 0.380 ms. That pass reads the volume per pixel. Why it takes longer was not measured.
- A cache for movers at rest would save only their capture: 0.017 ms with 20 boxes, 0.016 ms with 100 boxes and 0.036 ms with 20 round props. It would need about 15 MB more for each slot of the rest cache. So it was not built.

### Cuts that were tried

Sums of the pass's steps in ms, the least of 2 runs, before the merge of the face ease:

| Variant | 20 boxes | 100 boxes | Crowd | Cabin |
|---|---|---|---|---|
| Can-move rule, 8 lines | 1.150 | 1.334 | 1.198 | 1.675 |
| Independent steps side by side | 1.036 | 1.201 | 1.070 | 1.522 |
| Border taps look for a mover first | 1.149 | 1.362 | 1.203 | 1.676 |
| 4 lines | 1.129 | 1.280 | 1.168 | 1.637 |

- None of them is in the code.
- Side by side saves 0.11 to 0.15 ms. It drops the barriers between steps that write different parts of the volume's buffer. Vulkan's synchronization check tracks that buffer as a whole and reports a hazard, so the buffer must be split first. The images of this variant were not compared.
- 4 lines fail the walk: the floor's largest step is 1.52 at frame 121, and main has 1.17. A 0.4 cube on the 1 m grid blocks 0.38 to 2.22 of its silhouette, against 0.66 to 1.47 with 8 lines.
- 6 lines pass the walk with 1.14 at frame 38, but the spread is wider (0.44 to 1.83), and 22,124 furnace entries are off by more than 5%, against 18,100. Their cost was not timed. Between the costs of 4 and 8 lines, they would save about 0.02 ms.

## Repeated runs

The GPU was reset at 04:10:23 on 2026-12-10. One probe run crossed it, and one timing run started after it. Later runs of newer code replaced both, and no number here comes from them.
