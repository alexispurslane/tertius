# The closed share's fill against 88e5ef48d (#191)

The rule is in ARCHITECTURE.md, THE CLOSED SHARE. The takes are on aleph (RX 9060 XT, RADV), on the shaders of e1f53f908.

## The walk of #189

`docs/research/issue-189/scripts/walk-126.json` at 4.0428934 stops. Steps in levels of 255, by `popsnap.py` with the regions of `snap-steps/tools/steps.py`.

| Film | Region | Snap 7 | 28 | 48 | 68 | 89 | Largest elsewhere |
|---|---|---:|---:|---:|---:|---:|---:|
| main 3e0aa5bc3 | end left | 2.65 | 8.74 | 5.81 | 6.15 | 0.84 | 3.05 |
| | end right | 3.09 | 2.96 | 3.32 | 3.34 | 0.41 | 2.23 |
| | side left | 0.88 | 2.44 | 1.05 | 1.20 | 0.86 | 7.18 |
| | side right | 0.81 | 1.28 | 1.12 | 1.01 | 0.42 | 6.74 |
| | floor | 0.81 | 0.71 | 1.07 | 0.84 | 0.17 | 1.17 |
| 88e5ef48d | end left | 0.53 | 3.06 | 3.83 | 1.40 | 5.82 | 2.46 |
| | end right | 7.64 | 8.14 | 4.00 | 0.44 | 0.45 | 4.55 |
| | side left | 1.59 | 2.03 | 0.65 | 4.04 | 2.05 | 5.35 |
| | side right | 3.54 | 2.83 | 0.22 | 3.25 | 0.44 | 6.06 |
| | floor | 2.91 | 3.06 | 1.03 | 7.04 | 5.07 | 11.03 |
| the rule | end left | 0.55 | 3.12 | 4.21 | 1.43 | 5.76 | 2.51 |
| | end right | 7.70 | 8.19 | 4.12 | 0.44 | 0.47 | 4.56 |
| | side left | 1.67 | 2.16 | 0.68 | 4.11 | 2.04 | 6.75 |
| | side right | 3.57 | 2.84 | 0.23 | 3.22 | 0.42 | 6.10 |
| | floor | 2.74 | 3.06 | 1.42 | 7.25 | 5.04 | 9.65 |

The floor's mean changes by -0.23 levels from frame 18 to 19, against -10.75 on 88e5ef48d and +0.06 on main. Its largest step elsewhere is now at frame 77, which has another cause. The left side's step at frame 63 rose from 5.35 to 6.75. It is 6.73 with no fill at all, and 7.18 on main.

![Frames 18 and 19](floor-18-19.jpg)

![Six other frames](walk-frames.jpg)

## The taps that still scale

`tools/count.py` counts the separated taps at frame 18 whose fill multiplies the light by more than 5 and adds more than 0.5: 462, against 499 on 88e5ef48d. The fault's own tap went from 9.25 to 0.498, where its seen plane alone gives 0.493.

`tools/left.py` casts rays through the cones of the 462 taps, and gives each hit the light of the best aligned plane of its cell. It estimates the light, because a plane holds one mean.

| Where the cell stands | Taps | Seen planes alone | Filled | Rays | Filled over 3 times the rays |
|---|---:|---:|---:|---:|---:|
| More than 15% of rays escape (outdoors) | 420 | 6.92 | 68.38 | 60.42 | 35 |
| The rest | 42 | 3.89 | 31.96 | 22.56 | 18 |

So most of them need the fill. Only a few of the last 18 were looked at. Their dark surfaces lie in the cells beside the source cell, or in planes that no cell sees. One example is the tap of cell (14, 9, 15) along direction 4. Its source cell (15, 8, 15) has three hidden planes that the open space sees, but none of them faces the direction. Its large dark plane (slot 1, projected area 0.716) is seen by no cell.
