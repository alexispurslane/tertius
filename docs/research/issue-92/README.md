# The sweeps with one invocation per cell (#92)

A sweep (`volume_sweep.comp`) carries the light of one bounce through one grid of the light volume, slice by slice, in 32 directions, one work group per direction. Each slice waits for the light of the slice before it, behind a barrier, so the slices form a chain, and the sweep's time is the chain's length times the time of one link. On main 77287260e the work group had 9 × 9 invocations, and each of them swept four cells of the 18 × 18 slice one after the other, so each link waited on four cells' reads in turn. The work group now has one invocation per cell of the slice. Each cell computes the same light from the same last slice. The change was found in #205 (`docs/research/issue-205` on that branch), where it took each sweep to 0.35 to 0.4 of its time. This branch holds the dispatch change alone, on main, without the far light or the turned lines.

All measurements are on aleph (RX 9060 XT, RADV), Release builds of main 77287260e and of this branch, 1920 × 1080 at 2/3 render scale (`tools/ab-timing`).

## Cost

Five interleaved runs of each scene, against main:

| Scene | main | This branch | Difference |
|---|---|---|---|
| Exit cabin (`ter-kh4g-cabin-timing`) | 8.431 ms | 8.207 ms | −0.223 ms, every run differs |
| Deck (`temporal-upscale-timing`) | 7.128 ms | 6.987 ms | −0.141 ms, the runs overlap |

The light volume pass falls by 0.223 ms in the exit cabin and by 0.201 ms on the deck. A first take of the same runs, while other work loaded the machine to a load average of 27, gave bimodal frame times and is not used.

The sweeps, from three interleaved runs with step timestamps:

| Sweep | Exit cabin: main | This branch | Deck: main | This branch |
|---|---|---|---|---|
| Bounce 1, 0.25 m grid | 0.060 ms | 0.021 ms | 0.065 ms | 0.026 ms |
| Bounce 1, 0.5 m grid | 0.064 ms | 0.024 ms | 0.068 ms | 0.027 ms |
| Bounce 1, 1 m grid | 0.045 ms | 0.015 ms | 0.049 ms | 0.019 ms |
| Bounce 2, 0.25 m grid | 0.060 ms | 0.021 ms | 0.065 ms | 0.025 ms |
| Bounce 2, 0.5 m grid | 0.064 ms | 0.024 ms | 0.067 ms | 0.027 ms |
| Bounce 2, 1 m grid | 0.044 ms | 0.015 ms | 0.049 ms | 0.018 ms |
| The six sweeps | 0.337 ms | 0.120 ms | 0.363 ms | 0.142 ms |

Every other step of the volume pass changes by 0.003 ms or less. #92's first criterion asks that the six sweeps cost at most about 0.03 ms more than before #75's hand-over, which added 0.150 ms to them. They now cost 0.217 ms (exit cabin) and 0.221 ms (deck) less than on main, so they cost less than before the hand-over. The 1 m grid, which reads no coarser grid, falls as much as the others: its extra time was the same chain of four cells per link.

## Pictures

#75's record, taken on aleph with each tree's own Release build:

- The four still scenes (`docs/research/grid-share/tools/still-*.json`: the corridor, the cockpit, the deck and the orbit hallway), each at main's settled exposure (2.658, 1.667, −0.056 and 4.210 stops): all 60 frames of each are byte-identical to main.
- The corridor walk of #73 (`tools/research73/walk.json` of research/issue-73-dump, 180 frames at 2.2586665 stops): all 180 frames are byte-identical to main.

## Tests

The whole rendering suite passes on this branch: 4,745 passed, 0 failed, 18 skipped. #75's continuity tests are among them, unchanged.
