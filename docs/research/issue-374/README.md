# Issue #374: update the ray scene's level of an anchored mesh in place at a rebase

Result: not merged. An in-place update makes a rebase frame cheap, but on aleph's driver (RADV, RX 9060 XT) a bottom level built with `AllowUpdate` traces slower in every frame. A rebase happens about once per 2 km of travel near the ground, so the steady cost outweighs the saving. Main keeps its full rebuild of the anchored mesh's level at a rebase. PR #384 holds the code.

## What the branch did

`RayScenePass` built the bottom level of an anchored mesh once, with `PreferFastTrace | AllowUpdate`. At a rebase, it recorded an update (mode `UpdateKhr`) from the new vertex range, with the level as both source and destination, instead of a new build. `AnUpdatedGlobeLevelTracesAsANewLevelDoes` flew over the pole of a globe of 256 × 128 segments, through rebases in frames 0, 1 and 53, and found that the probes' hits on the updated level matched those on a level built again at each rebase.

## Timings

All runs are on aleph's RX 9060 XT at 2/3 render scale. The GPU lock was held alone, each tree had 5 interleaved runs, and each run started under a 1-minute load of 6. The force tree adds `scripts/force-rebase-374.patch`, which rebases the globe whenever a rebase may happen (every second frame), to an anchor that alternates by 1 mm.

| Comparison, demo-surface | GPU frame span, median | "ray scene: bottom levels", mean per frame |
|---|---|---|
| main 71c47f9b6 | 9.056 ms | 0.211 ms |
| branch 332cfb3fe (update in place) | 9.194 ms, +0.138 ms, every run differs | 0.210 ms |
| branch with the forced rebase | 9.234 ms | 0.243 ms, so about 0.065 ms in a frame that rebases |
| branch without `AllowUpdate` (`scripts/no-allowupdate.patch`), second session | 9.068 ms against main's 9.066 ms, within the noise | n/a |
| main 58c90147a with the forced rebase (the full rebuild) | 10.086 ms against 9.135 ms | 0.904 ms against 0.211 ms, so about 1.39 ms in a frame that rebases |

- The branch's +0.138 ms on demo-surface is all ray tracing: the screen probes' rays +0.098 ms, the cache update +0.025 ms and the reflection rays +0.021 ms (`timing/surface-update-and-forced-rebase.txt`).
- The tree without `AllowUpdate` is the same code with no updatable level, and it times like main (`timing/surface-control-without-allowupdate.txt`). So the flag alone makes the globe's level trace slower. A likely reason is that RADV does not compress an updatable level's nodes on RDNA4. The driver source was not checked.
- The deck has no anchored mesh, and the branch timed within the noise of main there: +0.003 ms (`timing/deck.txt`).
- Main's rebuild costs about 1.39 ms in a frame that rebases (`timing/surface-main-rebuild-and-forced-rebase.txt`). Each mesh already has a bottom level of its own on main, so this is the globe's build alone. Runs 2 and 5 of that session ran at a rising load. Runs 1, 3 and 4 gave 0.908 to 0.911 ms.

## The next step, if the rebase frame ever shows

The ray scene can keep an anchor of its own with a longer reach than the drawn view's. Every secondary ray starts at least `RayOriginOffset`, 1 cm, off its surface (`ray_origin.glsl`). A level placed by the top level's float transform from an anchor 16 km away rounds by at most 1 mm, and the globe's own vertices, up to about 131 km from the anchor, round within the same float range as they do now. So the ray scene would rebuild the globe's level only when the eye moves about 16 km from that anchor near the ground, about 8 times less often than now, with no steady cost. It needs a copy of the vertices for the ray scene (about 1 MB for the globe), a hit shader that reads the corners through that copy, and a top-level transform from the ray scene's anchor.

## Files

- `timing/`: the reports of `tools/ab-timing/ab_report.py` for each session, the trees and the loads of each run.
- `scripts/`: the forced-rebase and no-`AllowUpdate` patches, and the session scripts (their paths point at the scratch folder of the session that ran them).
