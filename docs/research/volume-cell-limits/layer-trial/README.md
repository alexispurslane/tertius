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
