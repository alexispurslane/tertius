# The layer-rule trial of #47

Research record of the second fallback for #47, tried on 2026-11-29. The first fallback, opaque walls, has its record on the branch `issue-47-opaque-walls`, in `docs/research/volume-cell-limits/trial`. The wiki page [light-volume-walls](https://github.com/alexispurslane/tertius/wiki/light-volume-walls) holds the decisions.

The rule, at commit 97997790c of this branch:

- The source pass (`volume_source.comp`) marks an axis of a cell as a wall axis when one bucket's surface covers 0.9 or more of the cell's cross-section on that axis. It keeps the three marks in the sign bits of the transfer's rgb, which holds light and is never negative.
- In a cell with a wall axis, the sweep (`volume_sweep.comp`) keeps only the taps whose offset on that axis is 0, and keeps their weights. The dropped share is the light that met the wall.
- The wall's own cell faces leave the clear share of the kept taps. The constant `WallFacesStayInClear` (false in the commit) keeps main's clear share instead.
- `tapCrossesAxis` in `volume.glsl` states which taps cross an axis, for this rule and for the read of #49 in `volume_filter.comp`.

The record was copied from the ignored folder `captures/issue47/layer` of the worktree `t3-b67add1f-0dc50d255c9044c2`. The scripts name that worktree's folders and the shared content root. They show how each value was made. They are not tools to call from here.

## Trees, commits and shaders

Every run below ran in the worktree `t3-b67add1f-0dc50d255c9044c2` at commit 97997790c. Main's runs put main's four volume shaders back from 4163e5a3b. `git diff --stat 4163e5a3b origin/main -- src content` printed nothing at origin/main 8b75d7955, so main's renderer had not changed since then.

| State | Volume shaders (sha256 of the four files, first 12) |
|---|---|
| main | fdc67162ec77 |
| layer rule | 0eff58a9e73c |
| layer rule, `WallFacesStayInClear = true` | 1ee00f10b014 |

Main's halves of the pictures are the fallback trial's takes: `captures/issue47/gain/deck-main` and `captures/issue47/cockpit/fixed-main-5.94955` from `captures/issue47/main-tree` at 4163e5a3b, and `captures/issue47/trial/pairs/old-main`. Their exposures are the same as the layer rule's takes.

| Picture | Shuttle sha256 | Exposure (stops) |
|---|---|---|
| `deck-pair-60.jpg` | 5fa69fb0be66 (fixed, shared content root) | −0.04481906 |
| `cockpit-pair-60.jpg` | 5fa69fb0be66 (fixed) | 5.94955 |
| `old-shuttle-cockpit-pair-60.jpg` | 796463e0bfdf (old, the worktree's own content folder) | 6.0043726 |
| `wall-wash-pair.jpg`, `closed-box-gap1.6-pair.jpg` | none: test scenes built in code | fixed by the test |

## Files

Scripts:

- `timing.sh`, `timings.sh`: the deck timing, main and the layer rule alternating, two runs each.
- `volume-values.sh`, `force_values.py`: one run of every light volume test class and the wall scenes of the opaque-walls record. `force_values.py` puts a failing check before each numeric check, so that each test prints its value, and removes the #47 and #56 skips.
- `chain-b.sh`: runs the three value runs and the wash pictures one after another.
- `pictures.sh`: the wash and closed-box pictures of the layer rule.
- `takes.sh`: the deck and cockpit takes of the layer rule at main's settled exposures.
- `pair_pictures.py`: the wash and closed-box pairs, with the red excess of main, the opaque walls and the layer rule.
- `table.py`: builds `table.md` from the value runs.

Values:

- `table.md`: every measured value of main, the opaque walls (the fallback's run), the layer rule and the layer rule with main's clear share.
- `values/main`, `values/layer`, `values/clear`: each run's `run.txt` (tree, commit, state, shader hash), `report.txt` (the reported values), `summary.txt`, `patch.txt` and `lock.log` (the test output, with the forced failures' values).

Timing:

- `timing/`: the four runs' logs and `gpu-timings.json`, and `timings.log` with each run's frame span, volume, sweeps and sources.

Pictures:

- `pictures/`: the five pairs, main left and the layer rule right, with each take's `take.txt` and the wash pictures' `run-layer.txt`.
- `cost/`: the shipped head's cost against main. It holds the Linux workbench A/B (the reference: the volume pass is 0.015 ms faster) and the Mac trace of the deck (information only). Its README gives the numbers.

## The three measurements

Measured on 2026-11-29 after the trial, on the build that the trial left: the moving camera, the constant `WallFacesStayInClear` and the replay of the deck's two foot bands. The files are in `measurements/`.

Every take below ran with the dynamic render scale as the demo runs it. Every exposure is main's settled value from a probe of main with auto exposure, held for both halves of a video.

| Take | Tree | Commit | Shuttle sha256 | Exposure (stops) |
|---|---|---|---|---|
| Deck video, main | `captures/issue47/main-tree` | 4163e5a3b (an export with no commit) | 5fa69fb0be66 (fixed, shared content root) | 2.8312 |
| Deck video, layer rule | worktree `t3-b67add1f-0dc50d255c9044c2` | db26020de (`src` equal to 97997790c) | 5fa69fb0be66 | 2.8312 |
| Old-shuttle walk, main | `captures/issue47/main-tree` | 4163e5a3b (an export with no commit) | 796463e0bfdf (old, the worktree's own content folder) | 2.4775 |
| Old-shuttle walk, layer rule | worktree `t3-b67add1f-0dc50d255c9044c2` | db26020de | 796463e0bfdf | 2.4775 |
| Deck still, constant on | worktree `t3-b67add1f-0dc50d255c9044c2` | db26020de with `WallFacesStayInClear = true` | 5fa69fb0be66 | −0.04481906 |
| Old cockpit still, constant on | worktree `t3-b67add1f-0dc50d255c9044c2` | db26020de with `WallFacesStayInClear = true` | 796463e0bfdf | 6.0043726 |

The old-shuttle video is in the record as a smaller encoding of the same 180 frames (`measurements/video/cockpit-main-vs-layer.mp4`, H.264 at CRF 26, 2,177,430 bytes). The first encoding, at CRF 18 and 6,421,999 bytes, is `captures/issue47/layer/video/cockpit-main-vs-layer.mp4` in the worktree, with its frames in `captures/issue47/layer/video/cockpit-pairs/`.

Video files (`measurements/video/`):

- `deck-video.json`, `cockpit-video.json`: the two demo scripts of the videos, 180 frames each, a capture and a dump on every tick.
- `deck-probe.json`, `cockpit-probe.json`: the probes of main with auto exposure that gave the exposures and the snap plans.
- `deck-probe-exposure.json`, `cockpit-probe-exposure.json`: the probes' exposures. The deck uses capture x00550, the old shuttle tick 1186.
- `probe-sheet.jpg`: the probes' frames, to choose the walks.
- `snaps.py`: the snap plan of a probe. A grid of width w snaps when the camera's position in its frame crosses (k + 0.5)·w on an axis.
- `videos.sh`: the four video takes. Its two cockpit takes filmed the fixed apron camera, because `cockpit-video.json` lacked the step to follow-camera then.
- `videos-cockpit.sh`: the rerun of the two cockpit takes with the corrected script.
- `deck-main.take.txt`, `deck-layer.take.txt`, `cockpit-main.take.txt`, `cockpit-layer.take.txt`: each take's tree, commit, content root, shuttle hash, exposure and script.
- `frames.py`: the snaps of a video from the layer take's dumps, the largest change of each region's mean red between neighbor frames, and the side-by-side frames.
- `deck-frames.txt`, `cockpit-frames.txt`: the output of `frames.py`, the tables of frame-to-frame changes with the snap frames.
- `deck-means.npz`, `cockpit-means.npz`: each region's mean red per frame, for main and the layer rule.
- `main-snap-steps.txt`: main's change of each region at each snap frame, for the issue on main's snap steps.
- `deck-main-vs-layer.mp4`: the deck video, main left and the layer rule right, 180 frames at 20 fps, 4,749,733 bytes.
- `cockpit-main-vs-layer.mp4`: the old shuttle's walk toward the cockpit, main left and the layer rule right, 180 frames at 20 fps, 2,177,430 bytes.
- `cockpit-frames-116-117.jpg`: frames 116 (top) and 117 (bottom) of the old-shuttle walk. At frame 117, a snap of the 0.5 m grid, the layer rule's surplus light on the corridor ceiling goes away.

Constant files (`measurements/constant/`):

- `constant-stills.sh`: sets the constant, builds, takes the two stills, puts the constant back and builds again.
- `shader.txt`: the sha256 of `volume_source.comp` with the constant on, 240b8b9c357e.
- `deck-clear.take.txt`, `old-clear.take.txt`: the two takes' records.
- `regions.py`, `regions.txt`: the 120-frame means of main, the layer rule, the rule with the constant on and the opaque walls, per region.
- `deck-constant-pair-60.jpg`, `old-shuttle-cockpit-constant-pair-60.jpg`: frame 60, main left and the rule with the constant on right.

Replay files (`measurements/replay/`), CPU only:

- `deck_feet_split.py`: the foot bands' light from above under main's rule and the layer rule, split by lines that cross a surface and open lines, with the plates' bounce light held. It runs on the dump `captures/issue47/gain/deck-dump/f60` of the walls' build.
- `replay.py`: the replay module that `deck_feet_split.py` imports.
- `left-main.txt`, `left-layer.txt`, `right-main.txt`, `right-layer.txt`: the four runs.
- `feet-split.txt`: the split of the two bands' change.

## Main's steps at the grid snaps, the first measurement of #67

Taken on 2026-11-29 between two steps of #47's hardening, for the bug #67. It is the old shuttle's corridor walk, the same script and frame plan, on main's own build (`captures/issue47/main-tree`, an export of 4163e5a3b; `git diff --stat 4163e5a3b origin/main -- src content` printed nothing) with the fixed shuttle (sha256 5fa69fb0be66) from the shared content root. Main's settled exposure at tick 1186 was 2.477539, the old shuttle's value, so the walk holds 2.4775. The files are in `main-snaps-67/`.

- `run.sh`: the probe with auto exposure, then the walk at the held exposure, each under the GPU lock.
- `probe.take.txt`, `walk.take.txt`, `probe-exposure.json`, `exposure.txt`: the takes' records and the exposure that the walk held.
- `frames67.py`: the snaps from the walk's dumps, each region's mean red per frame, the tables, the captioned frames and the pair at the largest step.
- `walk-frames.txt`: the tables. The largest change at the snaps of each grid, the old shuttle's snap frames, and the frames without a snap.
- `walk-means.npz`: each region's mean red per frame.
- `main-fixed-shuttle-walk.mp4`: the walk, main alone, 180 frames at 20 fps, 1,838,167 bytes. The caption names the grids that snap on each frame.
- `largest-step-126-127.jpg`: frames 126 and 127, where a snap of the 0.5 m grid brings a yellow wash onto the right wall and the ceiling (+80.45 levels on the dark-canopy region).
- `run-rule.sh`, `walk-rule.take.txt`: the same walk under the layer rule, this worktree's Release demo at the pushed head 4893138c1, the fixed shuttle, exposure 2.4775.
- `compare-rule.py`, `rule-compare.txt`, `walk-rule-means.npz`: the rule against main, per region, at the snap frames, over all frame pairs, and the means at frames 96 to 118. The rule's own step at frame 117 is the same on the fixed shuttle as on the old one: −5.90 levels on the overhead-panel region.
- `fixed-shuttle-main-vs-layer.mp4`: main left and the rule right, 180 frames at 20 fps, 2,169,730 bytes. `rule-frames-116-117.jpg`: frames 116 (top) and 117 of it.
