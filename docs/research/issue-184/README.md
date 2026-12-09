# The exceptions of the light volume's taps (#184): pictures

Research record of PR #187. Each still is main `c11f90f1b` on the left and a variant on the right, at main's settled
exposure (cabin 0.186 stops, deck -3.138, crowd -9.213, corridor 4.065), 1920 x 1080 at 2/3 render scale, after 90
frozen frames. Each crop sheet is main | variant | the largest channel step times 8, at 2x.

- `still-*.png`, `candidate-*.png`: the candidate, which takes the plane that closed a tap's line as its hit, sends one
  rate per plane and leaves the finer planes out of the plane visibility.
- `rounded-cabin.png`, `still-cabin-no-rounding.png`: the cabin without the rounded pass.
- `roundsmooth-cabin.png`: the cabin with smoothstep(0.25, 0.75) in place of the rounded pass.
- `finer-vis-cockpit.png`, `hit-crowd.png`, `no-hit-cockpit.png`, `one-rate-cockpit.png`: one removal each.
- `apply.py` applies each variant to the shaders, `diff.py` counts the changed pixels, `make.py` writes the still scripts.
