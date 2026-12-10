# The line across the walk's floor (#191)

On #189's walk (`walk-126.json`, held at 4.0428934 stops), frames 100 to 124, a straight line crosses the floor, and the floor is brighter beyond it. The line is real. The floor's mesh folds there: the near side is a ramp that rises 9.95 degrees toward the line, and the far side is flat. The fold is 4.18 m ahead of the eye at frame 110.

![Frame 110](floor-line-110.png)

## The step against a ray reference

Each value is the light on the flat side over the light on the ramp side at the fold, at frame 110. x is the distance across the cabin from the eye. The branch is 11b0bf2b7, and main is 3e0aa5bc3.

| x (m) | Reference, indirect diffuse | Branch | Main | Reference, total light | Branch | Main |
|---|---|---|---|---|---|---|
| -2.2 | 1.06 | 4.66 | 3.71 | 1.04 | 1.90 | 1.08 |
| -2.0 | 1.21 | 3.75 | 3.51 | 1.22 | 2.36 | 1.25 |
| -1.4 | 1.89 | 1.25 | 1.33 | 2.29 | 1.35 | 1.16 |
| -0.65 | 2.24 | 1.16 | 1.17 | 3.28 | 1.43 | 1.25 |
| 0.65 | about 2.2 | 1.27 | 1.26 | 3.17 | 1.59 | 1.28 |
| 1.4 | 1.94 | 1.16 | 1.15 | 2.28 | 1.61 | 1.24 |
| 2.0 | 1.18 | 1.74 | 1.73 | 1.20 | 2.34 | 1.39 |

![The indirect diffuse ratio across the floor](floor-line-ratio.png)

The reference is a CPU path tracer on the frame's own triangles, with 3 million samples per point and up to 8 diffuse bounces. The noise of a diffuse ratio is 0.013 to 0.032. Glass counts as open, the sky is black, and there is no haze and no specular bounce. The reference's total is the engine's direct light plus the reference's indirect light.

- From -1.6 to +1.6 m the step is right in sign and too weak, on the branch and on main.
- Main's indirect diffuse has nearly the same ratios, but it is about 20 times weaker, so the direct light hides the line outside the middle.
- Beside the walls (x up to -1.8 m, and from 2.0 m) the step is too strong. The railing posts cause it (#201). A post is 5 cm wide, and a column of a plane's mask on the 1 m grid is 25 cm wide, so the post's planes close lines that pass about 10 cm from it. With the two posts' planes left out of the read on the 1 m grid, the indirect diffuse ratio at x = -2.0 falls from 3.75 to 1.32, and at x = 2.0 from 1.74 to 1.15. The dark lobes at the posts' feet go too.
- The excess on the left came with PR #199: 0.95 at d81726824, and 3.51 after it. That PR raised the flat side from 0.024 to 0.135 (the reference has 0.095), and the ramp side stayed near 0.03 (the reference has 0.079).

Why the middle is too weak is not proven. The volume may lose low light from outside the front windows (#205).
