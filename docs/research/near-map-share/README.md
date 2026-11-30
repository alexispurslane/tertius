# The near map's share of the face draws (issue #74, pull request #85)

The near map is the environment map of the camera's own frame. Each draw redraws one face of one map. Before #74, every map took its turn evenly, so in the shuttle, with four maps, a turn of the near map's six faces took 24 draws. The easing of #26 spread each face's diffuse light over those 24 draws, and a walking frame showed ambient light from places up to a turn behind the eye. Since #74, the near map takes 3 of every 4 face slots, and each map eases over one turn of its own schedule: 8 draws for the near map and 72 for the far maps. `ARCHITECTURE.md` ("Which faces a frame draws") states the rule.

## The still

`corridor-frame-136-main-head-settled.jpg`: the corridor walk's frame 136, where main's left-wall error is largest. Left: main 77e7203f6. Middle: the head of #85 (04d0dc6a0). Right: the settled light, from main 77e7203f6 with every face of every map refreshed on every draw. Each tree is an export with its own git, rendered on the Mac (Apple M1 Max) at 1280 x 720, headless, with the fixed lunar shuttle (`model.glb` sha256 5fa69fb0be669664d2f0986700c027d176c7bde524ae643df9d3c2a7122331d5) and the exposure held at 2.4775 stops. Left wall: main 89.5 levels, head 62.3, settled 48.5. Whole frame: main 107.5, head 93.4, settled 90.8.

## #74's measure over the whole walk

The walk is `scripts/corridor-walk.json`, 180 frames of one tick each. The table gives |build - settled| in levels of 255 of the luminance (Rec. 709 weights on the 8-bit channels), over #74's regions.

| Mean | Dark canopy | Overhead panel | Left wall | Cabin floor | Console | Right wall | Whole frame |
|---|---|---|---|---|---|---|---|
| main 77e7203f6 | 5.07 | 5.57 | 13.68 | 1.63 | 2.80 | 2.18 | 5.30 |
| head 04d0dc6a0 | 2.41 | 2.49 | 4.62 | 0.78 | 1.38 | 1.24 | 1.88 |

| Largest | Dark canopy | Overhead panel | Left wall | Cabin floor | Console | Right wall | Whole frame |
|---|---|---|---|---|---|---|---|
| main 77e7203f6 | 23.55 | 23.25 | 41.06 | 6.74 | 13.59 | 7.65 | 19.23 |
| head 04d0dc6a0 | 12.87 | 10.44 | 15.06 | 2.73 | 5.04 | 4.07 | 8.73 |

The patches of (build - settled), followed along the settled walk's optical flow (the patch script of #73, walk mode): main has 89 step events and 30 fade events; the head has 83 and 26. The head's total weight (area x peak) is 0.53 of main's.

## Steps between neighbor frames

The settled light cannot serve as the reference for a step between two frames. It is redrawn at every place of the eye, so it jumps on its own when the eye passes something: on the left wall by 12.04 levels at frame 109. Each build's own largest step between neighbor frames, in levels, with the frame:

| Build | Dark canopy | Overhead panel | Left wall | Cabin floor | Console | Right wall | Whole frame |
|---|---|---|---|---|---|---|---|
| main 77e7203f6 | 18.47 (101) | 4.49 (45) | 8.28 (64) | 1.90 (123) | 6.01 (115) | 2.88 (138) | 2.84 (64) |
| head 04d0dc6a0 | 18.81 (101) | 4.41 (45) | 8.44 (64) | 1.92 (143) | 6.15 (115) | 2.26 (138) | 3.08 (64) |
| settled | 17.70 (101) | 4.22 (45) | 12.04 (109) | 1.95 (135) | 6.20 (115) | 2.35 (138) | 4.28 (113) |

The steps fall on the same frames in both builds, from the view's own motion, and differ by at most 0.62 levels. The head is no steppier than main.

One other easing was tried and rejected: the near map eased over two of its turns (16 draws). It gave a left-wall mean error of 8.22 levels, and its largest step of (build - settled) on the overhead panel stayed above main's.

## The cost on the Linux GPU

One job on the workbench's RTX 2000 Ada (`e64ce588`), main 22fc1729c against the head of #85 on that base (79d7bfe45), 6 rounds per scene at 1920 x 1080, the order reversed each round. Main 77e7203f6 (#89) does not touch the environment maps or the faces pass. The table gives sums of the GPU passes without the headless capture readback, in ms, compared only in pairs of runs of the same mode (#82).

| Scene | main (median) | head (median) | head - main, same-mode pairs (median) | Faces pass, head - main |
|---|---|---|---|---|
| Deck | 13.570 | 13.584 | +0.025 | +0.027 |
| Corridor | 9.943 | 9.987 | +0.043 | +0.041 |

The whole difference lies in the faces pass. A near map's face draws every object, while a far map's face leaves out the frames below its own, and the near map now draws 3 of every 4 faces.

## What the far maps lose

At one face per draw in the shuttle's four maps, a far map's turn is 72 draws, 1.2 s at 60 draws per second, where every map took 24. Two shots were checked for a visible loss, each against its settled light, over the frame cut into ninths:

- The chase camera in climb-high (`scripts/chase-film.json`, 120 frames, -6.872757 stops), on main 22fc1729c and its head: at most 0.02 levels on main and 0.06 on the head.
- The climb from the cut to climb-camera (`scripts/climb-film.json`, 240 frames, -7.300574 stops), on the same base: at most 0.08 levels on main and 0.03 on the head.

In both shots the far maps' content barely changes within a few seconds, so the longer turn shows nothing.
