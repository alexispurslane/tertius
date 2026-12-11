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
