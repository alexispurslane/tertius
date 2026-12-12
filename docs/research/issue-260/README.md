# Issue 260: the walker's boot trail

## Summary

- On the boarding walk, the walker's boots left dark boot-shaped copies on the floor for about 8 frames.
- The trail was in the contact occlusion's history, not in the screen probes' temporal filter, as the issue first supposed.
- The fix clamps the contact occlusion's history into the range of its neighbors' new shares. The copies are gone. The pass costs 0.019 ms more than on main, and the deck's frame span stays within its noise.

## Terms

- The open share of a pixel is the share of its diffuse indirect light that geometry within 0.25 m lets through (ARCHITECTURE.md, "Contact occlusion"). 1 means that nothing blocks the light.
- View 1 (`TERTIUS_PROBE_VIEW=1`) shows the composite's diffuse indirect light: the probes' light times the open share.

## The bisect

The boarding walk (`docs/research/issue-237/boarding.json`) at 1280 × 720, view 1, frames 124, 128 and 132, crops around the feet. Columns: main f286d0d1d, `--contact-occlusion off`, and the probes' pixel history cut to 1 frame (`HistoryCap = 1` in `screen_probe_temporal.comp`).

![Bisect](pictures/bisect-frames124-128-132-cols-main-contact-off-probe-cap1.png)

| Variant | Trail |
|---|---|
| main | boot-shaped copies behind the left boot |
| contact occlusion off | gone |
| probes' pixel history of 1 frame | stays |

The surface test keeps a pixel's history while its surface stays. A blocker that moves changes the open share without changing the surface. So the history of 8 draws (`Cap`) kept the boot's darkening and faded it by 1/8 per draw.

## The fix

Before its blend, each pixel clamps its last share into the range of this draw's shares of the 3 × 3 pixels around it (THE CLAMP in `contact_occlusion.comp`). The pass runs in two dispatches. The first writes each pixel's fresh share, the share of this draw alone, into an image. The second clamps and blends, so every pixel sees its whole 3 × 3.

The first version clamped inside one dispatch, through the shared memory of each 8 × 8 group, and computed no share twice. But a pixel on a group's edge then clamped against 4 or 6 shares instead of 9. A narrower range pulls a still history to one draw's noise more often, and the groups' edge columns and rows flickered 15% more than the ones beside them (see "Measurements"). The pictures and the video below come from that first version. The two versions clamp the same trail, and they differ only in that flicker.

Columns: main, the clamp, contact occlusion off.

![Fix](pictures/fix-frames124-128-132-cols-main-clamp-contact-off.png)

The video shows the whole boarding film, 3 s at game speed, main on the left and the clamp on the right: [videos/boots-main-left-fix-right.mp4](videos/boots-main-left-fix-right.mp4).

A grain of dark pixels stays right behind the heel, on main and with the clamp. Those are pixels that the boot uncovers in this frame. The surface test rejects their history, so they start from one draw of 2 slices.

## Measurements

`WalkerTrailRenderTests` films a black boot with a leg that swings at 3.9 m/s ahead of a camera that walks at 1.5 m/s. It compares the floor that the boot left 2 to 8 frames ago with a still render of the boot at its last place (334 pixels at 640 × 360):

On the final head 337500ed6 (the two-dispatch clamp, with main cc259704d merged). "Without the clamp" removes only the clamp from that head's shader:

| Measure | Without the clamp | With the clamp |
|---|---|---|
| Open share | 0.919 against 0.993 | 0.984 against 0.993 |
| Diffuse light (probes × open share) | 8.3% under | 1.9% under |
| Probes' light | 0.9% under | 0.9% under |

The first measurements came from f073e8b83, the one-dispatch clamp before the branch took in main 5406484f0. There the diffuse light read 9.7% under without the clamp and 3.3% under with it, and the probes' light read 2.5% under. The open shares were the same as on the final head. The merge brought #243's guided probe rays, and it moved the probes' light from 2.5% to 0.9% under. The two-dispatch clamp and the later merge of #253 moved none of these numbers: the one-dispatch clamp at 04978affe, after the first merge, read 1.8% under.

The probes' remaining shortfall is not their pixel filter. At f073e8b83, with that history cut to 1 frame, 1.7% of the 2.5% remained. It comes from the light that their rays meet, such as the hash grid cache's mean over its frames.

Other tests:

- `AContactShadowFadesWithinTwoDrawsAfterItsBlockerMovesAway` (24 draws before): 2 draws after a box moved 1 m, its old foot reads 0.0900 against 0.0901 without contact occlusion. Without the clamp it reads 0.0711.
- `AStillContactShadowChangesLittleFromOneDrawToTheNext`: a still shadow changes 0.0060 per draw with the two dispatches, 0.0067 with the one, and 0.0058 without the clamp. The bound is 0.012.
- `AStillContactShadowChangesAsLittleOnTheEdgesOfThePassesGroupsAsBesideThem`: over 32 draws of a still shadow, the mean change per draw in the groups' edge columns and rows (x or y modulo 8 of 0 or 7), against the columns and rows beside them (1 or 6). The bound is 1.05 times.

| Clamp | Edge columns and rows | Beside them | Ratio |
|---|---|---|---|
| One dispatch, the window cut at the groups' edges | 0.00748 | 0.00652 | 1.15 |
| Two dispatches, the whole 3 × 3 | 0.00647 | 0.00636 | 1.02 |

The cost on aleph's RX 9060 XT, the deck (`scripts/temporal-upscale-timing.json`, 1920 × 1080), 5 runs per tree against main 5406484f0, medians of the run means (`tools/ab-timing/ab_report.py`):

| Measure | main | One dispatch | Two dispatches |
|---|---|---|---|
| Frame span without the capture pass, against main | 9.343 ms | +0.014 ms | −0.045 ms |
| Contact occlusion pass | 0.266 ms | 0.275 ms | 0.285 ms |

Both frame-span changes are within the runs' spread of 0.174 ms. The second dispatch costs 0.010 ms.

## Reproduction

`scripts/b.sh <name> [demo args]` films view 1 of the boarding from the branch's tree and keeps frames 110 to 140. `scripts/sheet.py` crops the feet. `scripts/v.sh <tree> <name>` films the full picture as a 60 fps video. `$SCRATCH` stands for a scratch folder.
