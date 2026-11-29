# The fallback trial of #47: opaque walls

Research record of the fallback that was tried on 2026-11-29 and does not ship. The wiki gives the result and the decision: [light-volume-walls, "The fallback that was tried: opaque walls"](https://github.com/alexispurslane/tertius/wiki/light-volume-walls#the-fallback-that-was-tried-opaque-walls).

The trial changes one rule of `src/Tertius.Rendering/Shaders/volume_source.comp`: a cell whose surface covers 90% or more of a cell face along one axis lets no light through (its clear value is 0). This branch, `issue-47-opaque-walls`, holds that shader at commit b8621b494, and its head after the pre-push cleanup is 2619205e1. The record was copied here from the ignored folder `captures/issue47/trial` of the worktree `t3-b67add1f-0dc50d255c9044c2`.

Nothing here builds or runs as it is:

- The three `.cs` files lie outside every test project, so nothing compiles them. To run one, copy it into `tests/Tertius.Rendering.Tests`.
- The scripts name the folders of that worktree (`captures/issue47/...`) and the shared content root. They show how each value was made, and they are not tools to call from here.

## Trees, commits and shaders

| Values | Tree | Commit | `volume_source.comp` |
|---|---|---|---|
| Test values (`values/`) | the worktree `t3-b67add1f-0dc50d255c9044c2` | 4163e5a3b (`main`) with the test code uncommitted | main's (sha256 2536901bae0b) or the trial's (106ce4b8a46d), copied in for each run |
| Timing (`timing/`) | the same worktree | 2619205e1 | main's or the trial's, alternating, in the same tree |
| Pictures, main's half | `captures/issue47/main-tree`, an export of `main` with its own git | 4163e5a3b | main's |
| Pictures, the trial's half | the worktree | 2619205e1 | the trial's |

Each run's own `run.txt`, log or caption names its tree, commit and shader.

## The shuttle in the pictures

| Shuttle | sha256 | Content root | Pictures |
|---|---|---|---|
| Fixed | 5fa69fb0be669664d2f0986700c027d176c7bde524ae643df9d3c2a7122331d5 | the shared content root | `deck-pair-60.jpg`, `cockpit-pair-60.jpg`, `terminal-pair-60.jpg`, and the timing |
| Old | 796463e0bfdfcc534ad69e9f1a481b574beb5866da5e048962471e03bb9b9ed6 | the worktree's own content folder | `old-cockpit-pair-60.jpg` |

The two test scenes in `pictures/` (`wall-wash-pair.jpg` and `closed-box-gap1.6-pair.jpg`) are built from boxes in code and use no shuttle.

## Files

Test code:

- `VolumeWallWashesOnMain.cs`: the wall scenes of the parked branch `t3/light-volume-wall-sides`, copied as tests for `main`: a wash along a straight wall and along a slanted wall, two walls that meet inside one cell, the light near and behind a wall's end, and closed boxes, alone and above a floor.
- `VolumeWallPictures.trial.cs`: the picture test of the trial. It writes the test scenes' pictures when `TERTIUS_WALL_PICTURES` names a folder.
- `VolumeWallPictures.walls.cs`: the same picture test as the parked branch had it, for comparison.

Run scripts:

- `volume-tests.sh`: every light volume test class and the copied wall scenes, with main's or the trial's shader, under the GPU lock.
- `values.sh`: five test files with every range check forced to fail, so that each test prints its value.
- `timing.sh`: one timed run of the deck (frame 399 of the trace script, 120 frames, 1920 x 1080) with main's or the trial's shader.
- `takes.sh`: the trial's picture takes at main's settled exposures, and the terminal's takes of `main`.
- `cockpit.json`: the demo script of the cockpit takes (the cockpit at 1:41).
- `pair_pictures.py`: puts main's picture and the trial's side by side, with a caption and the red excess (R − G) of each.
- `nosebounds.py`: prints the bounds of the shuttle model and of its glow materials. It needs `docs/research/light-volume-walls/tools/glbcell.py` of the parked branch.

Replay (`replay/`):

- `deck_floor_senders.py`: the deck floor's light from above, split by the plate that sends it, under main's rule or, with `--opaque`, the trial's.
- `deck_floor_split.py`: where the deck floor's light comes from by direction, with the trial's rule.
- `senders-main.txt`, `senders-opaque.txt`, `split-opaque.txt`: their output on the deck dump f60 of the parked branch.

Values (`values/`):

- `tests-main/`, `tests-trial/`: one run of the light volume tests and the wall scenes, with `run.txt` (tree, commit, shader), `report.txt` (the measured values), `summary.txt` and `lock.log` (the test output).
- `values-main/`, `values-trial/`: the run of `values.sh`, with `run.txt` and `lock.log`. The values are in the failure messages of `lock.log`.
- `failed-main.txt`, `failed-trial.txt`: the tests that failed in each of the two `tests-*` runs.

Timing (`timing/`):

- `timing-1-main`, `timing-1-trial`, `timing-2-main`, `timing-2-trial`: each run's log, with the tree, commit, shuttle hash and shader, and its `gpu-timings.json`. The frame span was 23.65, 23.65, 23.62 and 23.55 ms.

Pictures (`pictures/`), main left and the trial right, each with one exposure settled on `main` and held for both halves:

- `deck-pair-60.jpg`: the timing deck, frame 60, exposure −0.04481906 stops.
- `cockpit-pair-60.jpg`: the cockpit at 1:41, frame 60, 5.94955 stops.
- `old-cockpit-pair-60.jpg`: the same view with the old shuttle, 6.0043726 stops.
- `terminal-pair-60.jpg`: the station terminal (HUB / 14 kiosk), frame 60, 4.10633 stops.
- `wall-wash-pair.jpg`: the wall wash test scene at −2.5 stops.
- `closed-box-gap1.6-pair.jpg`: the closed box with a floor 1.6 cells under it.
