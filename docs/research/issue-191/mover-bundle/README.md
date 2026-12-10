# The movers' bundle (#191)

How moving objects block light in the light volume. The design is in ARCHITECTURE.md ("The movers' bundle") and in `volume_movers.glsl`. This folder holds the measurements.

Terms:

- A tap is the line between two neighbor cells along which light goes from one to the other.
- A mover is a surface of an instance that moves or deforms in the frame.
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

## The crate that stops

A crate that stops changes from a mover to a surface at rest in one frame. `tools/CrateStopProbe.cs.txt` puts a 0.4 m or 0.8 m crate on the floor of a room that only glowing panels light, so that all of its light comes from the volume. The crate keeps its place and changes only its group. The table gives the largest change of a 20 × 20 pixel box at 960 × 540 in that frame, in levels, over 8 places:

| Crate | Distance | Median | Lowest and highest |
|---|---|---|---|
| 0.4 m | 1.7 m | 49 | 16, 68 |
| 0.4 m | 3.2 m | 10 | 5, 29 |
| 0.4 m | 6.2 m | 3 | 1, 5 |
| 0.8 m | 3.2 m | 13 | 6, 32 |
| 0.8 m | 6.2 m | 4 | 2, 7 |

- On the base the step is 0, because it treats both groups alike. Its moving crate has the dark shade of the crate at rest.
- A path trace of the room (`tools/crate-path-trace.py`) gives the right shade 8 to 25 cm beside the crate. Its radiance was turned into levels with a gamma of 2.2, so the numbers are approximate. At 1.7 m, the moving crate is off by 12 levels on average and the crate at rest by 27, mostly too dark. At 3.2 m, they are off by 28 and 23, both too light.
- `pictures/crate-stops.png` and `pictures/crate-stops.mp4` show the step. Both show the worst place at 1.7 m.
- In the demo's `drop-box` scene, the box lands and keeps its pose from that tick on. So it changes its group once.

## Repeated runs

The GPU was reset at 04:10:23 on 2026-12-10. One probe run crossed it, and one timing run started after it. Later runs of newer code replaced both, and no number here comes from them.
