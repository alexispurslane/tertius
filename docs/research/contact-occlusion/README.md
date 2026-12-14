# Contact occlusion: hardening record (#70)

This folder records the hardening of the contact occlusion pass of issue #70. The design and its measurements are on the wiki page `contact-occlusion`. `ARCHITECTURE.md`, "Contact occlusion", describes the code.

## Coverage of the changed lines

`coverage.sh` ran `ContactOcclusionRenderTests` and `ShaderConstantsTests` of Rendering and the `ScriptCommand*` tests of Host with coverage, in Debug and Release, at e114e58f1, then `tools/coverage/changed-lines.py` against `main` c0b1d63bf. Rendering ran 48 tests and Host 288, all passed in both configurations.

The changed lines: 223 of 226 covered (98.7 %), branches 47 of 68 (69.1 %). The three uncovered lines:

- `ContactOcclusionPass.cs:71`, the refusal of a device on which RG16F cannot be a storage image. `VulkanDevice` requires `shaderStorageImageExtendedFormats`, which makes the spec require RG16F storage, so no device that a test can make reaches it.
- `ContactOcclusionPass.cs:199`, the false return of `BindsByParity`. Only a broken invariant reaches it, and a failed contract is a bug. The review of pull request #71 then removed `BindsByParity`: it compared a record with the descriptor writes beside it, so it could not catch a wrong write (mutant C06 left it green).
- `CompositePass.cs:113`, the disposal of the empty share when the composite's creation fails, an allocation failure that no test can cause.

The partial branches are the false sides of the contracts' conditions, the null sides of `contactOcclusion?.` in `ResizeTargets`, `ReadOpenShare` and `AssertContactOcclusionInvariants` with the pass off (a test hook and a resize without the pass, which `WithTheScreenTracerOffTheImageIsUnchanged` draws but does not resize), and the null sides of `?? throw` on the screen tracer's pyramid, which the renderer always makes with the pass.

## Mutation testing

`mutants.json` is the list for `tools/mutate.py`: 27 mutants of `contact_occlusion.comp`, one of the composite's multiply, 10 of the C# of the renderer and the pass, and one of the headless runner's option. Every run took the GPU lock alone on the development Mac. The `runs/` folder holds each run's `results.json`, and the lines of run B, which a time limit stopped after 11 of its 19 mutants.

| Run | Commit | Mutants | Result |
|---|---|---|---|
| A | f4cbfc754 | S01 to S20 | 6 killed, 14 survived |
| B (stopped) | f4cbfc754 | S21 to C03 | 4 killed, 6 survived, P01 did not build |
| C | f4cbfc754 | P01 (rewritten to `*= 1.0`), C04 to C10, H01 | 7 killed, 2 survived |
| D | e114e58f1, the new tests | the 20 survivors except S20 and S27 | 10 killed, 10 survived |

Totals at e114e58f1: 39 mutants, 27 killed, 12 survived, of which 3 are equivalent (S19, S20, S27) and 9 are judgment calls. The score is 27 of 39, or 27 of the 36 mutants that are not equivalent (75 %).

The first runs found one fault in the tests. The two films of the contact tests never set the snapshot's time. The headless clock reads it, so each draw stepped 0 s, counted as a still, and reset every history. So the fade test passed with a history of 64 draws and with no history at all. Commit e114e58f1 sets the time and adds the tests that killed the history mutants.

| id | place | change | first run | final | killed by, or the reason |
|---|---|---|---|---|---|
| S01 | `contact_occlusion.comp:42` | radius 0.25 to 0.5 m | survived | killed | ABoxFartherThanTheRadiusDoesNotDarkenAFloorPoint |
| S02 | `contact_occlusion.comp:45` | falloff over the whole radius | killed | killed | AFloorPointAtTheFootOfABoxReceivesLessDiffuseIndirectLight |
| S03 | `contact_occlusion.comp:50` | 1 step per side | killed | killed | AFloorPointAtTheFootOfABoxReceivesLessDiffuseIndirectLight |
| S04 | `contact_occlusion.comp:53` | no plane tolerance | survived | killed | AFacetedSphereWithSmoothNormalsBlocksLittleOfItsOwnLight, since #81 (see "The plane tolerance (#81)") |
| S05 | `contact_occlusion.comp:55` | history of 64 draws | survived | killed | AContactShadowFadesWithinTwentyFourDrawsAfterItsBlockerMovesAway |
| S06 | `contact_occlusion.comp:55` | no history | survived | killed | AStillContactShadowChangesLittleFromOneDrawToTheNext, TheFootOfABoxDarkensAlikeWhenTheViewRollsEitherWay |
| S07 | `contact_occlusion.comp:90` | no fallback to the center ray | survived | survived | Judgment: the fallback guards a division by a near-zero dot product, a texel plane along the ray. Without it the slab's depth lands far off the sphere and the step reads no blocker, nearly what the fallback gives; no test scene has such a texel. |
| S08 | `contact_occlusion.comp:95` | slabs without a back | survived | killed | AThinPoleInFrontOfAFarWallLeavesNoDarkHaloOnTheWall, since #84 (see "The blocker behind its front (#84)") |
| S09 | `contact_occlusion.comp:103` | slab front ignored | killed | killed | AFloorPointAtTheFootOfABoxReceivesLessDiffuseIndirectLight, AnOpenFlatWallHasAnOpenShareOfOne |
| S10 | `contact_occlusion.comp:111` | tolerance not a plane | survived | survived | Judgment: see T02 in "The plane tolerance (#81)". |
| S11 | `contact_occlusion.comp:113` | blockers do not sink | survived | killed | AFacetedSphereWithSmoothNormalsBlocksLittleOfItsOwnLight, since #81 (see "The plane tolerance (#81)") |
| S12 | `contact_occlusion.comp:117` | no falloff at the edge | survived | survived | Judgment: the falloff only smooths a blocker that crosses the radius over time. A still image at the tests' points changes by less than 1 %, and a film of a blocker crossing the edge would test the absence of a pop, which no image metric here measures reliably. |
| S13 | `contact_occlusion.comp:126` | view vector of the camera, not the point | survived | survived | Judgment: the camera's forward vector stands in for the vector to the point; at the tests' points, within about 30° of the view's center, the two give shares within the tests' 1 % to 3 %. |
| S14 | `contact_occlusion.comp:130` | half the screen radius | killed | killed | AFloorPointAtTheFootOfABoxReceivesLessDiffuseIndirectLight |
| S15 | `contact_occlusion.comp:135` | slices over a quarter turn | survived | killed | TheFootOfABoxDarkensAlikeWhenTheViewRollsEitherWay |
| S16 | `contact_occlusion.comp:135` | slices do not turn | killed | killed | AFloorPointAtTheFootOfABoxReceivesLessDiffuseIndirectLight |
| S17 | `contact_occlusion.comp:148` | low horizons swapped | killed | killed | AContactShadowFadesWithinTwentyFourDrawsAfterItsBlockerMovesAway, AnOpenFlatWallHasAnOpenShareOfOne, AnOpenFloorPointReceivesTheSameDiffuseIndirectLight |
| S18 | `contact_occlusion.comp:153` | linear steps | survived | survived | Judgment: the squares of the step fractions put more steps near the point than linear steps. That is a sampling choice; with 4 steps and the history of 8 draws, both give the tests' shares within their bounds. |
| S19 | `contact_occlusion.comp:153` | a step can read the pixel itself | survived | survived | Equivalent: a step under 1 pixel reads the point's own slab, which lies on its own tangent plane, so its height is within the tolerance and it reads no blocker, as the clamp to 1 pixel gives. |
| S20 | `contact_occlusion.comp:158` | horizon 0 not clamped to the hemisphere | survived | survived | Equivalent: h0 = −acos(cos0) with cos0 ≥ cos(n − π/2) gives h0 ≥ n − π/2, and h0 ≤ 0 ≤ n + π/2 for n in [−π/2, π/2], so the clamp never changes h0. Not rerun. |
| S21 | `contact_occlusion.comp:163` | no ratio: plain GTAO sum | killed | killed | AFlatFloorSeenAtAGrazingAngleKeepsAllItsDiffuseIndirectLight, AnOpenFlatWallHasAnOpenShareOfOne |
| S22 | `contact_occlusion.comp:163` | no slice: 0 | survived | survived | Judgment: no slice is counted only when the normal lies along every slice's axis, a surface seen exactly edge-on, which covers no pixel area; with 2 slices at different angles it cannot happen. |
| S23 | `contact_occlusion.comp:189` | history never holds | survived | killed | AStillContactShadowChangesLittleFromOneDrawToTheNext, TheFootOfABoxDarkensAlikeWhenTheViewRollsEitherWay |
| S24 | `contact_occlusion.comp:197` | fixed blend from the first draw | killed | killed | AnOpenFlatWallHasAnOpenShareOfOne, AnOpenFloorPointReceivesTheSameDiffuseIndirectLight |
| S25 | `contact_occlusion.comp:198` | history keeps the fresh share | survived | killed | AStillContactShadowChangesLittleFromOneDrawToTheNext |
| S26 | `contact_occlusion.comp:199` | composite reads the fresh share | survived | killed | AStillContactShadowChangesLittleFromOneDrawToTheNext, TheFootOfABoxDarkensAlikeWhenTheViewRollsEitherWay |
| S27 | `contact_occlusion.comp:176` | sky share 0 | survived | survived | Equivalent: only the composite reads the open share, and it returns before the multiply on a sky pixel (distance ≤ 0), the same test that makes the pass write the sky's share. Not rerun. |
| P01 | `composite_pass.glsl:105` | composite does not multiply | killed | killed | AFloorPointAtTheFootOfABoxReceivesLessDiffuseIndirectLight |
| C01 | `VulkanRenderer.cs:485` | 0 slices admitted | killed | killed | ASliceCountOutsideOneToFourIsRefusedWhenTheRendererIsMade |
| C02 | `VulkanRenderer.cs:485` | 5 slices admitted | killed | killed | ASliceCountOutsideOneToFourIsRefusedWhenTheRendererIsMade |
| C03 | `VulkanRenderer.cs:2237` | slices never reach the shader | survived | killed | OneSliceAndTwoSlicesWalkDifferentDirectionsInADraw |
| C04 | `VulkanRenderer.cs:1135` | composite resized first | killed | killed | AResizedRendererDrawsTheSameContactsAsAFreshOneOfItsSize |
| C05 | `VulkanRenderer.cs:2236` | composite multiplies with the pass off | killed | killed | AContactShadowFadesWithinTwentyFourDrawsAfterItsBlockerMovesAway, AFloorPointAtTheFootOfABoxReceivesLessDiffuseIndirectLight |
| C06 | `ContactOcclusionPass.cs:167` | a set reads its own history | survived | killed | AContactShadowFadesWithinTwentyFourDrawsAfterItsBlockerMovesAway, AStillContactShadowChangesLittleFromOneDrawToTheNext |
| C07 | `ContactOcclusionPass.cs:170` | bound record of the wrong parity | killed | killed | AResizedRendererDrawsTheSameContactsAsAFreshOneOfItsSize, AnOpenFlatWallHasAnOpenShareOfOne, EmittedLightIsUnchangedAtTheFootOfABox |
| C08 | `ContactOcclusionPass.cs:124` | last column of groups dropped | survived | killed | AnOpenFlatWallHasAnOpenShareOfOne |
| C09 | `ContactOcclusionPass.cs:157` | one image for both histories | killed | killed | AResizedRendererDrawsTheSameContactsAsAFreshOneOfItsSize |
| C10 | `CompositePass.cs:137` | composite binds the empty share | killed | killed | AResizedRendererDrawsTheSameContactsAsAFreshOneOfItsSize, AnOpenFlatWallHasAnOpenShareOfOne, EmittedLightIsUnchangedAtTheFootOfABox |
| H01 | `ScriptCommand.Options.cs:125` | --contact-occlusion off ignored | killed | killed | TheContactOcclusionOptionTurnsTheHeadlessRenderersContactOcclusionOffAndOnKeepsIt |

## The plane tolerance (#81)

Issue #81 asked for a scene that needs the plane tolerance, or for its removal. The tilted floor needs none: the tangent cut keeps it open without the tolerance. A curved mesh with smooth normals needs it. Each facet of such a mesh is flat, but its normals lean toward the facet's corners, so a facet rises above the tangent plane of a point near a corner.

`AFacetedSphereWithSmoothNormalsBlocksLittleOfItsOwnLight` draws a sphere of 12 segments and 6 rings at 320 × 240, at 1.5 m and, scaled by 4, at 6 m. It counts the sphere's pixels whose open share is below 0.99, of 15,988, and requires fewer than a third. `tools/mutate.py` ran the three mutants of the tolerance again on aleph, on commit 054b42172:

| id | change | pixels below 0.99 at 1.5 m and 6 m | result |
|---|---|---|---|
| none | | 1,471 and 2,480 (9 % and 16 %) | |
| T01 (S04) | no plane tolerance | 10,510 and 11,464 (66 % and 72 %) | killed |
| T02 (S10) | a blocker up to the tolerance is no plane, but still sinks | 2,254 and 3,231 (14 % and 20 %) | survived |
| T03 (S11) | blockers do not sink | 5,805 and 7,842 (36 % and 49 %) | killed |

T02 is a judgment call. A blocker that sinks below the plane mostly gives a direction below the point's tangent, which sets no horizon. Off the slice's plane, such a direction can still lie above the tangent's cosine to the view vector, so T02 darkens 1.5 times as many pixels at 1.5 m and 1.3 times as many at 6 m. A bound tight enough to fail it would sit within 4 points of the unmutated 16 % at 6 m.

A finer sphere has fewer dark pixels with the tolerance: 77 of 16,676 at 24 segments and 36 of 16,896 at 48 segments, at 1.5 m. Most of those lie at the outline.

## The blocker behind its front (#84)

Each slab counted at the near end of its part within the radius. Where its visible front lay outside the radius, that end lay on the radius, where the falloff gives no weight. Since #84 the slab counts at its first point within 0.8 × the radius, or at its point nearest the surface point where it does not come that close.

`pictures/issue-84-open-share.png` shows the open share of the contact scene at 320 × 240, main on the left and #84 on the right, levels stretched from 0.6 to 1. The camera sees the box's front and top. Main darkens only the floor at the front; #84 also darkens the floor along the box's sides, which the camera does not see. `pictures/issue-84-pillar-room.png` crops the pillar room at frame 360 with its settled auto exposure, main left at 6.672 stops and #84 right at 6.672 stops. There the screen probes already see most of these blockers, and the two images differ by an RMS of 0.0014 of full scale.

`pictures/issue-84-column.png` shows the case of the issue: a dark column 0.4 m wide, 0.4 m deep and 1 m tall, of albedo 0.05, on a white floor, in the environment's light alone. The camera looks 50° down, so it sees the column's front and top, and not the floor behind them. #348's head eda464977 is on the left and #84 on the right. The crop is 160 × 80 pixels of a 480 × 360 render, enlarged 4 times, in gray, with its levels stretched from 70 % to 100 %. On the left, only the floor in front of the column darkens. On the right, the floor along both sides of the column darkens too, where the column's body stands behind its visible front.

The deck film (`scripts/temporal-upscale-timing.json`, 120 frames at 1920 × 1080 and −0.04 stops) of #84 differs from that of #348's head by 0.013 display levels on average, and by 0.014 in its largest frame. 0.002 % of its pixels differ by more than 8 levels. The mean difference of each pixel over the film darkens only contacts: the floor along the ramp's curb and the foot of the box beside the ramp, by at most 11.9 levels at one pixel. It shows no halo, that is, no darkening away from a contact.

Variants measured on the floor point of `AFloorPointBehindAThickBoxDarkensWhereTheBoxsVisibleFrontLiesOutsideTheRadius`, its light with contact occlusion over its light without, and the pass's time on the deck (6 interleaved runs on aleph at 2/3 scale, against main a8f72f331 at 0.305 ms):

| Variant | 1 slice | 2 slices | Pass, ms |
|---|---|---|---|
| main | 0.9995 | 0.9993 | 0.305 |
| the nearest point, and the near end, the larger weighted cosine | 0.984 | 0.987 | not measured |
| the first point at full weight, and the near end, the larger weighted cosine | 0.937 | 0.969 | 0.358 |
| the first point at full weight alone (merged) | 0.937 | 0.969 | 0.313 to 0.314 |

The values in the table are stills of one draw, after 32 warm-up draws, with the blue-noise mask from before #311. Main's mask of #311 (0074516b3) moved the still with 1 slice to 1.000 at the test's three pixels. In one draw, the clamp into the 3 × 3 range holds the share at 1 where none of the nine neighbors' slice angles crosses the box. So the test now takes the mean of a still film of 32 draws. Over 64 draws with the mask of #311, the merged variant keeps 0.980 of the light with 1 slice and 0.968 with 2, and mutant F01 (the near end alone, as before #84) keeps 0.9995. With 1 slice, 19 of the 64 draws show 1.000. So with few slices, the clamp pulls the share behind a small blocker toward open: with the default of 2 slices the point keeps 0.968, where the count of directions below gives 0.917.

The cost against main after #348 merged (0074516b3), 6 interleaved runs of each tree on the deck at loads of 17.6 to 23.6 on 32 threads: the pass took 0.305 ms on main and 0.316 ms with #84 (+0.010 ms). The GPU frame span without the capture pass took 8.855 and 8.932 ms (+0.077 ms), and the runs overlap. Against #348's head eda464977, the pass took 0.307 and 0.310 ms, and the frame span 8.931 and 8.890 ms (−0.041 ms). The frame's change has both signs in the two A/Bs, within the runs' noise.

A count of 200,000 cosine-weighted directions gives an open share of 0.917 within 0.25 m there. `tools/mutate.py` ran 6 mutants on f417e96b8, all killed:

| id | change | killed by |
|---|---|---|
| F01 | the near end alone, as before #84 | AFloorPointBehindAThickBoxDarkensWhereTheBoxsVisibleFrontLiesOutsideTheRadius |
| F02 | the full weight's sphere at the radius | AFloorPointBehindAThickBoxDarkensWhereTheBoxsVisibleFrontLiesOutsideTheRadius |
| F03 | that sphere's far end | AFloorPointBehindAThickBoxDarkensWhereTheBoxsVisibleFrontLiesOutsideTheRadius, TheFootOfABoxDarkensAlikeWhenTheViewRollsEitherWay |
| F04 | the nearest point alone | AFloorPointBehindAThickBoxDarkensWhereTheBoxsVisibleFrontLiesOutsideTheRadius, TheFootOfABoxDarkensAlikeWhenTheViewRollsEitherWay |
| F05 | slabs without a back (S08) | AThinPoleInFrontOfAFarWallLeavesNoDarkHaloOnTheWall |
| F06 | the clamp's window cut at the 8 × 8 groups | AStillContactShadowChangesAsLittleOnTheEdgesOfThePassesGroupsAsBesideThem |

F06 checks the lattice test at its new size of 320 × 240. At 160 × 120, main's own ratio of the two means moved from 1.02 to 1.10 when the box moved by 1 to 3 cm, and #84 moved it to 1.09. At 320 × 240 it lies from 0.95 to 1.01.
