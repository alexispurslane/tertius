# Issue 260: the walker's boot trail

## Summary

- On the boarding walk, the walker's boots left dark boot-shaped copies on the floor for about 8 frames.
- The trail was in the contact occlusion's history, not in the screen probes' temporal filter, as the issue first supposed.
- The fix clamps the contact occlusion's history into the range of its neighbors' new shares. The copies are gone, and the deck's frame span grows by 0.018 ms.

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

Before its blend, each pixel clamps its last share into the range of this draw's shares of the 3 × 3 pixels around it (THE CLAMP in `contact_occlusion.comp`). The neighbors' shares come through shared memory inside the 8 × 8 group, so no share is computed twice. A pixel on a group's edge clamps to the neighbors that the group holds.

Columns: main, the clamp, contact occlusion off.

![Fix](pictures/fix-frames124-128-132-cols-main-clamp-contact-off.png)

The video shows the whole boarding film, 3 s at game speed, main on the left and the clamp on the right: [videos/boots-main-left-fix-right.mp4](videos/boots-main-left-fix-right.mp4).

A grain of dark pixels stays right behind the heel, on main and with the clamp. Those are pixels that the boot uncovers in this frame. The surface test rejects their history, so they start from one draw of 2 slices.

## Measurements

`WalkerTrailRenderTests` films a black boot with a leg that swings at 3.9 m/s ahead of a camera that walks at 1.5 m/s. It compares the floor that the boot left 2 to 8 frames ago with a still render of the boot at its last place (334 pixels at 640 × 360):

| Measure | Without the clamp | With the clamp |
|---|---|---|
| Open share | 0.919 against 0.993 | 0.984 against 0.993 |
| Diffuse light (probes × open share) | 9.7% under | 3.3% under |
| Probes' light | 2.5% under | 2.5% under |

The probes' 2.5% is not their pixel filter: with that history cut to 1 frame, 1.7% remains. It comes from the light that their rays meet, such as the hash grid cache's mean over its frames.

Other tests:

- `AContactShadowFadesWithinTwoDrawsAfterItsBlockerMovesAway` (24 draws before): 2 draws after a box moved 1 m, its old foot reads 0.0900 against 0.0901 without contact occlusion. Without the clamp it reads 0.0711.
- `AStillContactShadowChangesLittleFromOneDrawToTheNext`: a still shadow changes 0.0067 per draw, against 0.0058 without the clamp. The bound is 0.012.

The cost on aleph's RX 9060 XT, the deck (`scripts/temporal-upscale-timing.json`, 1920 × 1080), 5 runs per tree against main 5406484f0, medians of the run means:

| Measure | main | The clamp |
|---|---|---|
| Frame span | 9.621 ms | 9.639 ms |
| Contact occlusion pass | 0.265 ms | 0.277 ms |

## Reproduction

`scripts/b.sh <name> [demo args]` films view 1 of the boarding from the branch's tree and keeps frames 110 to 140. `scripts/sheet.py` crops the feet. `scripts/v.sh <tree> <name>` films the full picture as a 60 fps video. `$SCRATCH` stands for a scratch folder.
