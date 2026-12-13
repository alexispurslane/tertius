# Design D2: design D with the core's rays taken from its screen footprint (#281, research)

No Unreal Engine source was read for this work.

Design D draws only the lobe's 7.2° core at every roughness, with c = tan²θc / (α² + tan²θc) (0.91 at roughness 0.2,
0.80 at 0.25, 0.66 at 0.3). Its record is `../design-d/`. D2 keeps c and changes only the rays' estimator: the resolve
takes up to 32 more block rays from the screen footprint of the pixel's core (`screen_trace_resolve.comp`).

## The heads

| Tag | Head | What it is |
|---|---|---|
| main | 5b8c739aa | main with #300's history and #304's stored unit, plus this branch's `GlossyFloorRenderTests.cs` and the research dump patch, in the tree `r281D2-m5b` |
| D2 base | febabc2ff | research-281-D (e1a96c125) with the 0.25 and 0.3 cases, the plateau foot test and #300's two commits as cherry-picks |
| D2 fix | 042e68342 | the base merged with main 7528ef7e9 (633576ce1), main's foot bounds (125c71643), the footprint reuse (30672db42) and the merge of main 5b8c739aa (042e68342) |
| byte order | d27d2dbe5 | the core draw takes its angle from the mask's angle byte (section 8) |
| count | 85bfadb61 | the footprint ray count as a setting, and the 2.5 px reach skip (section 9) |
| register fix | 24d51c716 | the integrate carries one value of the core correction across its loops (section 11); the final numbers of sections 11 and 12 |
| merge of main 63b4c52f8 | b7edc5565 | #305 (shadow pass only); the final A/B of section 13 |
| skip dropped | 79789ce91 | the 2.5 px reach skip removed (section 9); the radius sources and the 32 row of section 14 |
| round 3 | 81d598773 | the radius sources, the foot lock of 0.0132 (section 14) |
| merge of main a5278e5ef | b11c1225f | the revert of #305; the final A/B of section 15 |
| round 4 | fdd126e29 | the base of the balanced mask trees K and A and the box-off trees (section 16) |

The screening runs (`out/rep-x-*.txt`) ran on febabc2ff plus one shader edit of `scripts/xp.py` each. The final numbers
come from 042e68342 with the 0.25 held lag case, which this record's commit adds. The deck timing ran before the merge
of 5b8c739aa was committed (section 6).

## 1. Roughness 0.25 and 0.3 on design D

The shard, mottle and foot grain tests have cases at 0.25 (byte 64) and 0.3 (byte 77). On design D with #300's hold fix
(8ac38848d for the shards, c7d871525 for the foot grain, both before f837ee12d) the core's variance shows plainly at both:
walk shards 30 to 47, and the foot grain 0.0145 at 0.25 and 0.0105 at 0.3. On febabc2ff the 0.25 foot reads 0.0149. Main reads 0.0007 there
(its probes alone reflect above 0.2). `media/r25-video-frames-40-100.png` shows the 0.25 walk: D's foot is a ragged
grainy fade, main's a smooth wide fan.

## 2. The foot grain test against the eye

The eye was right. The test of research-281-DA (fbd3a15ef) failed D + A at 0.0238 against 0.0200 for two reasons:

1. Its bound was main e0cf1a686's 0.0200, and main 1b6a83776 itself read 0.033 to 0.036.
2. It divided the grain by the band's own mean light. D's band is 15 % brighter than the path trace's, and main's 11 %
   darker, so a brighter foot read as less grainy.

The test now divides by the plateau: the mean brightest settled light of the band's columns. The band comes from the
settled mean of the pose's HDR, so it works where main has no rays. A first try against the settled mean was wrong: a
long history keeps its noise into the settled frames, and the difference cancelled it. On main 1b6a83776 the plateau
test read 0.0124 to 0.0134, D 0.019 and D + A 0.008: the eye's order. The path trace's own fade reads 0.4 of main's.
`media/foot-test-region-main-D-DA-r20.png` and `media/foot-test-region-main-DA-r20-band.png` crop the test's frames and
band: D's walk shows vertical streaks, main's coarse blotches, and D + A is the smoothest.

The orchestrator accepted the plateau normalization. The test's bound at 0.2, 0.25 and 0.3 is now a lock: the foot
grains no more than D2's worst phase at 0.2 on 042e68342, 0.0131 (`AGlossyFloorsDoorwayFootGrainsNoMoreThanDesignD2Did`
`UnderAWalkingEye`). The lock guards against regression. It does not claim that the grain is gone:

- At 0.25 the foot's fine grain is still a visible fault, where main's probes show a smooth fan.
- The footprint's ray count (`FootprintBlocks` in `screen_trace_resolve.comp`) decides how far the resolve reduces it
  (section 8).
- The plain walk videos at 0.2 and 0.25 stay part of the check.

## 3. The 0.25 contact edge (6.29 px against 5.94)

The cause is main's #292 "known share" in the probes' filter, harmonics and integrate. #300 is not the cause.

| Tree | Contact edge at 0.25 (px) |
|---|---|
| research-281-correction 2ca07802f | 5.86 |
| correction + #300 | 5.84 |
| correction + main, no #300 | 6.30 |
| research-281-with-300 ef6b627b0 | 6.29 |
| correction + main, KnownSharePower 0 | 6.01 |
| correction + main, the correction's integrate | 5.37 |
| correction + main, filter and harmonics known shares reverted | 5.04 |
| correction + main, all known shares reverted | 4.66 |
| correction + main, rays below the plane traced again | 7.98 |

#292's trace change alone narrows the contact. At 0.25 the composite's 1 / (1 − c) has no effect, because the probes'
`wide` is 0 below CellLobeAlpha 0.2. The path trace's contact is 3 px.

Over three noise phases (the test now takes `P300_PREROLL`), the contact at 0.25 reads:

| Tree | Contact at 0.25, phases 0/1/2 (px) |
|---|---|
| design D e1a96c125, before the footprint rays | 6.29 / 6.27 / 6.03 |
| D2 base febabc2ff | 6.29 / 6.26 / 6.03 |
| D2 fix (2ef54f53d's code) | 6.08 / 6.09 / 5.96 |
| main 5b8c739aa, with this branch's test file | 26.73 / 25.96 / 25.63 |

Main has no rays at 0.25 and no such test: its probes' fan is 86 px wide at the far edge. An earlier version of this
record said that main read 6.08 px. That number was D2's. #292 caused the widening, and #281 adds nothing to it. The
test's contact bound at 0.25 is now D2's widest phase plus its spread: 6.09 + 0.13 = 6.22 px.

## 4. The fix: the core's footprint

On a plane, a half vector off the normal by δ turns the reflection by 2δ in the plane of incidence and by 2δ cos θi
across it. A turn of the reflection by an angle moves the reflected image on the screen by that angle times h / (d + h),
with h the hit distance and d the view depth. So the pixels whose reflections the core blurs together lie in an ellipse:
long axis along the screen's image of the plane of incidence, half widths 2δ h / (d + h) and that times cos θi, over the
pixel's angle. The resolve takes 32 block rays on a Vogel disk over half of that ellipse, turned per pixel and frame, with
the existing gate (`fits`) and weights (`borrowedRayWeight`). h is the nearest hit of the pixel's own and nearest blocks'
rays.

The screening (phase 0, roughness 0.2 / 0.25 where two values are given):

| Variant | Walk shards | Fringe mottle | Foot grain | Side edge (px) | Lamp halo (px) | Door edge lag | Held lag |
|---|---|---|---|---|---|---|---|
| D2 base | 26/32 | 0.0569/0.0558 | 0.0193/0.0149 | 9.97 | 233 | 0.460 | 0.83 |
| 16 blocks | 10/5 | 0.0663/0.0417 | 0.0123/0.0075 | 10.29 | 337 | 0.464 | 0.57 |
| 24 blocks | 9/1 | 0.0700/0.0419 | 0.0116/0.0071 | 10.31 | 324 | 0.408 | 0.51 |
| 32 blocks | 11/0 | 0.0701/0.0440 | 0.0113/0.0069 | 10.36 | 344 | 0.362 | 0.48 |
| 32 blocks, receiver's core gate | 13/1 | 0.0693/0.0434 | 0.0114/0.0071 | 10.31 | 331 | 0.362 | 0.50 |
| 32 blocks, h / (d + h) (the fix) | 4/5 | 0.0712/0.0482 | 0.0123/0.0072 | 10.70 | 242 | 0.340 | 0.54 |
| 32 blocks at share 1.0, h / (d + h) | 3/15 | 0.0650/0.0503 | 0.0116/0.0077 | 10.19 | 236 | 0.401 | 0.49 |

Without h / (d + h) the footprint reached about 14 px along at 0.2 (δ = atan α = 0.04 rad with α = roughness², over the
tests' pixel angle of about 0.0029 rad; an earlier draft said 43 px), and the lamps' 10 % halo grew to 324 to 344 px
against the path trace's 266. A gate on the receiver's own core changed it by 2 % only. The grain falls little from 16 to
32 blocks: at grazing angles the ellipse's short axis holds few distinct blocks.

Earlier screens on a base before #300's pull fix: a square of 7 × 7 blocks cut the shards to 3/1 but raised the mottle
to 0.088 and cost 0.68 ms. A temporal filter radius of 2 failed the doorway lag (0.595) and the held lag (1.10). A
clamp pull of 0 and a clamp width of 2.5 spreads traded mottle against lag.

## 5. The bar for D2 fix 042e68342 (noise phases 0, 1, 2)

At roughness 0.2:

| Bar point | Bound | D2 fix | Main 5b8c739aa | Result |
|---|---|---|---|---|
| 1. walk shards | at most 16 | 4/8/3 | 11/12/18 | pass (main fails phase 2) |
| 1. still shards | at most 16 | 1/2/2 | 1/2/2 | pass |
| 1. fringe mottle | at most 0.0742 | 0.0710/0.0570/0.0601 | 0.0343/0.0379/0.0376 | pass |
| 2. foot grain (test) | main, 0.0078 (now the lock 0.0131) | 0.0123/0.0124/0.0131 | 0.0072/0.0078/0.0078 | fail against main, the lock since |
| 3. side edge, rays' history, walk (test) | 10.1 to 11.6 px | 10.70 | 10.77 | pass |
| 3. left edge, composite, frame 100 (measure.py) walk / still | 10.1 to 11.6 px | 11.0 / 11.7 | 14.2 / 14.9 | walk pass, still 0.1 px wider |
| 3. lamps' 10 % halo, rays' history, walk | 266 ± 15 % | 242 | | pass |
| 4. r20 rest (split.py walk − still) | at most 0.393 | 0.305/0.305/0.302 | 0.339/0.335/0.342 | pass |
| doorway edge lag | main e0cf1a686, 0.4068 | 0.3396/0.3414/0.3381 | 0.3960/0.3942/0.3972 | pass |
| held lag of the moving block | at most 1.0 | 0.54 | 0.89 | pass |

At roughness 0.25:

| Bar point | Bound | D2 fix | Main 5b8c739aa | Result |
|---|---|---|---|---|
| 1. walk shards | at most 16 | 5/5/3 | 0/3/14 | pass |
| 1. still shards | at most 16 | 0/2/0 | 2/1/3 | pass |
| 1. fringe mottle | at most 0.0742 | 0.0477/0.0411/0.0445 | 0.0477/0.0545/0.0548 | pass |
| 2. foot grain (test) | main, 0.0008 (now the lock 0.0131) | 0.0072/0.0072/0.0077 | 0.0007 | fail against main, the lock since |
| far edge | at most 28.38 px | 28.19 | 86.74 (no rays) | pass |
| contact edge | at most 5.94 px (now 6.22) | 6.08 | 26.73 (no rays) | fail, passes the new bound (section 3) |
| held lag of the moving block | at most 1.0 | 0.57 | 0.84 | pass |

The held lag scene takes no noise phase, so its three phases read the same. At roughness 0.38: far edge 62.56 px (at
most 71.61), contact 19.29 px (at most 26.84), grain off the edges 0.0029 (main 0.0017, bound 0.0069), mottle 0.0178
(main 0.0302), moving block lag 0.69 frames (main 0.87).

What the pictures show (`media/r20-crop3x-pt-main5b8c-D2fix.png`, `media/r20-f070-main5b8c-D2fix.png`,
`media/r20-f100-main5b8c-D2fix.png`, `media/r25-f070-main5b8c-D2fix.png`, and the two videos):

- At 0.2 the fixed D's still matches the path trace closest. The lamp is a vertical streak, the dark floor is clean and
  the door's edge is smooth.
- Main 5b8c739aa shows a grey fan under each lamp, with specks, on the walk and in the still. The path trace has no fan.
- On the 0.2 walk the fixed D shows no specks and no fans. Its foot keeps a fine grain. Main's foot shows coarser
  blotches, which look no weaker to the eye. The test reads the fixed D's foot at 1.6 times main's: its 5 × 5 high-pass
  keeps fine grain and drops blotches wider than 5 px.
- At 0.25 the fixed D's foot keeps a visible fine grain where main shows a smooth wide fan. The core's variance still
  shows there.

## 6. GPU cost

`out/ab2-report.txt` holds the interleaved deck A/B, 6 runs each:

| Tree | Deck median (ms) | Screen trace resolve (ms) |
|---|---|---|
| research-281-D e1a96c125 | 8.648 | 0.085 |
| D2 base febabc2ff | 8.658 (within noise) | 0.085 |
| D2 fix | 8.839 (+0.191, every run differs) | 0.265 |

The memory clock was 1258 MHz in all busy samples but three (`out/ab2-clocks.csv`): one each at 1124 MHz (D), 772 and 96
MHz (D2 base). D already exceeds the 8.6 ms budget. The D2 fix tree was published while the merge of main 5b8c739aa lay
uncommitted in it, so its timing holds 30672db42's resolve and may hold #304's probe changes. The screen probes read
3.827 and 3.828 ms in D and the fix, so #304 moved nothing that the report shows.

## 7. The stored read X, and why it stays

The orchestrator asked to store the tail T = max(L_lobe − c·L_core, 0) in place of X = (L_lobe − c·L_core) / (1 − c),
because X looked like 166 times the tail at 0.1 and a division by 0 at roughness 0. Two readers need X itself, and in this
code X has neither fault. So X stays.

The integrate computes X without the division (`screen_probe_integrate.comp`):

```glsl
float core = screenTraceOn ? rayCoreWeightOf(s.roughness) : 0.0;
vec3 reflection = mix(g.reflection / known.y, harmonicIrradiance(g.c, dominant) / known.z,
    min(wide / max(1.0 - core, 1e-6), 1.0));
...
out_.v[at] = withFollowWeights(vec4(storedLight(irradiance), uintBitsToFloat(packSharedExponent(storedLight(reflection)))),
```

where

- `core` = c, the core's weight (1 at roughness 0, 0.91 at 0.2).
- `g.reflection / known.y` = the cells' read around the dominant direction. It is L_core, and also the cells' part of
  L_lobe.
- `harmonicIrradiance(g.c, dominant) / known.z` = the harmonics' read, the wide part of L_lobe.
- `wide` = the harmonics' share of L_lobe. It is 0 below roughness 0.447 (CellLobeAlpha 0.2).
- `reflection` = X. With L_lobe = mix(cells, harmonics, wide) and L_core = cells, (L_lobe − c·cells) / (1 − c) is
  mix(cells, harmonics, wide / (1 − c)). Wherever c is near 1, wide is 0, so X is the cells' read itself: no
  amplification, and 0 / 1e-6 = 0 at roughness 0.
- `storedLight` = main's stored unit (THE STORED UNIT in `screen_probe.glsl`). The only reader of the record,
  `screenProbeLightAt`, divides by the exposure scale.

The readers that need X:

- `missLightOf` (`screen_trace.glsl`): on a ray's miss, the light along the core is the probes' reflection at the pixel.
  X is that light. T is (1 − c) of it, 0.09 at 0.2, so a miss would turn nearly black.
- `leavingLightOf` (`screen_trace.glsl`): where the rays have no history, the light that leaves a glossy hit is the
  stored read alone. X is a whole reflection there, and T only the tail.

The composite needs no fallback: it always mixes in the rays' history.

The check (`scripts/R281X.cs`, `scripts/cnt.py` with #304's counter, `out/xcheck-summary.txt`): the doorway walk to frame
100 and 256 still frames, at roughness 0, 0.05, 0.1 and 0.2, phases 0 and 1, on 042e68342 and main 5b8c739aa.

- No packed word reached the top in any frame, in the fresh reflection, the history's reflection or the two short
  histories. The fix and main both read 0.
- No probe float (fresh light and history, lanes x, y, z) and no HDR value was NaN or infinite.
- At roughness 0 and 0.05 the floor's mean light in the still is main's to four places (ratio 1.0000). The mean
  absolute difference per pixel is 0.21 % and 0.27 % of the floor's mean light, against 0.01 % between two noise phases.
  It lies on the outline of the door's mirror image and in specks just below it
  (`media/r00-still-main-fix-diff50x.png`, the difference times 50 on the right). At c = 1 the composite gives X the
  weight 0 in both trees, so the difference is the rays' estimate: D's core draw and resolve, not X.

## 8. The 0.1 side edge: the core draw read the mask's two numbers in the wrong order

`ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo(26)` read a side edge of 4.80 px on the walk at roughness
0.1, against the path trace's 3.7 ± 1. Main 5b8c739aa reads 4.46 px. The test takes no noise phase, so one run of each
tree gives its value. Experiments on 9b5896460, one edit each (`scripts/xp3.py`, `scripts/xrun3.sh`):

| Tree | Walk side edge at 0.1 (px) | Still side edge at 0.1 (px) |
|---|---|---|
| main 5b8c739aa | 4.46 | 4.82 |
| design D 125c71643, before the footprint rays | 4.76 | not read |
| 9b5896460 | 4.80 | 4.96 |
| no view turn below CoreViewCosine | 4.80 | not read |
| design B's whole-lobe draw below 0.25 | 4.54 | 4.88 |
| the core draw's two numbers swapped | 4.50 | 4.87 |

"Not read" means the test stopped at the walk's failure. The footprint rays add 0.04 px only (D 4.76, D2 4.80), and the
view turn adds nothing. The core draw widens the edge.

The cause: `reflectionNumbersOf` gives the two numbers in the order (angle, radial). u.x comes from the blue-noise mask's
angle byte, and u.y from its radial byte. `native/stbn.c` spreads the angle byte by a distance that wraps around 256 and
the radial byte by a plain distance. Main's whole-lobe draw takes φ = 2π u.x. Design D's `coreHalfVector` took
r = √u.x and φ = 2π u.y, so the mask's wrapping angle set the draw's radius. The fix takes r = √u.y and φ = 2π u.x.
`ReflectionCoreTests.TheCoreDrawTakesTheMasksAngleAsItsAngleAndItsRadialNumberAsItsRadius` fails before the fix (the
draw of the numbers (0.0375, 0.0625) lay at 0.1936 of the cap's radius, √0.0375, not √0.0625 = 0.25) and passes after it.
The cap's integrals test passes before and after.

The fix has a cost at 0.2. Phase 0 runs of the fringe mottle and side edge tests, with 32 footprint rays (the design)
and 0 (`TERTIUS_FOOTPRINT_RAYS`, section 9):

| Byte order, footprint rays | Mottle at 0.1 | Mottle at 0.2 | Walk side edge at 0.1 (px) | Walk side edge at 0.2 (px) |
|---|---|---|---|---|
| fixed, 32 | 0.1237 | 0.0988 | 4.50 | 10.32 |
| old, 32 | 0.1521 | 0.0710 | 4.80 | 10.70 |
| fixed, 0 | 0.1251 | 0.0868 | 4.38 | 9.98 |
| old, 0 | 0.1525 | 0.0565 | 4.76 | 9.97 |

Main's mottle bars are 0.2118 at 0.1 and 0.0742 at 0.2. The side edge test at 0.2 asks for 11.6 ± 1 px. Over the three
noise phases the fixed order reads a mottle of 0.0988, 0.0986 and 0.0979 at 0.2, against 0.0710, 0.0570 and 0.0601 on
9b5896460. The foot grain at 0.2 reads 0.0124, 0.0132 and 0.0128, against the lock of 0.0131. So the fixed order
passes the 0.1 side edge and lowers the 0.1 mottle. It fails the 0.2 mottle and the 0.2 walk side edge, and the foot lock
by 0.0001 in phase 1. The footprint rays do not cause the 0.2 mottle: with none, the fixed order still mottles more.
This record does not explain why the correct order mottles more at 0.2. The choice between the two orders is the
orchestrator's.

## 9. The footprint ray count

`ScreenTrace.FootprintRays` (0 to 32, default 32) sets how many block rays a pixel takes from its core's footprint. The
research override `TERTIUS_FOOTPRINT_RAYS` sets it for every ScreenTrace that names no count, so the tests and the timed
demo read it. Commit 85bfadb61.

### Where the footprint costs nothing

- Pixels above MaxRoughness 0.5 already skip the whole gather: `startsReflection` is false there, and the resolve never
  calls `fittingRaysOf`.
- A pixel whose footprint reaches less than 2.5 px (`LeastFootprintReach`) now skips the footprint's work. The nearest
  pixel outside the 3 × 3 blocks that the loop leaves out lies 2.5 px from the pixel's center, so below that reach no
  footprint ray can join. The cutoff follows from that geometry, not from a tuned threshold. A mirror-like pixel has
  δ = atan(roughness²), so at roughness 0.1 the reach is at most about 3.4 px, and less where the hit is near the floor.
- With 32 rays the fringe mottle and side edge tests read the same numbers with and without the skip (`out/rep-new32-p0.txt`
  against `out/rep-swap-p0.txt`).
- On the deck the skip saves nothing measurable. The resolve took 0.265 ms with it and 0.265 ms without it (the skip A/B
  below).

### Quality by count, phases 0/1/2

Tests: `ASmoothFloorsWalkedReflectionHoldsNoDarkShards`, `ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid` and
`AGlossyFloorsDoorwayFootGrainsNoMoreThanDesignD2DidUnderAWalkingEye` (`scripts/curve.sh`, `scripts/curvesum.sh`).
"Fixed" is 85bfadb61, with the byte order of section 8. "Old" is 85bfadb61 with the old byte order (`r281D2-y-oldmap`).

| Order | Rays | Walk shards at 0.2 | Fringe mottle at 0.2 | Foot grain at 0.2 | Foot grain at 0.25 |
|---|---|---|---|---|---|
| fixed | 32 | 4/4/7 | 0.0988/0.0986/0.0979 | 0.0124/0.0132/0.0128 | 0.0072/0.0076/0.0077 |
| fixed | 16 | 5/5/5 | 0.0785/0.0776/0.0795 | 0.0126/0.0136/0.0130 | 0.0085/0.0087/0.0091 |
| fixed | 8 | 8/6/8 | 0.0765/0.0749/0.0763 | 0.0136/0.0150/0.0145 | 0.0087/0.0094/0.0096 |
| fixed | 4 | 27/17/16 | 0.0747/0.0732/0.0739 | 0.0151/0.0161/0.0160 | 0.0100/0.0103/0.0108 |
| old | 32 | 4/8/3 | 0.0710/0.0570/0.0601 | 0.0123/0.0124/0.0131 | 0.0072/0.0072/0.0077 |
| old | 16 | 8/4/3 | 0.0649/0.0545/0.0570 | 0.0122/0.0129/0.0134 | 0.0076/0.0075/0.0080 |
| old | 8 | 6/4/14 | 0.0630/0.0547/0.0578 | 0.0128/0.0131/0.0137 | 0.0087/0.0087/0.0091 |
| old | 4 | 9/9/6 | 0.0595/0.0512/0.0547 | 0.0143/0.0144/0.0151 | 0.0098/0.0095/0.0100 |

The bars: walk shards at most 16 (a quarter of main's 64), mottle at most main's 0.0742, foot grain at most the lock
0.0131. In the fixed order, fewer rays lower the mottle and raise the shards and the foot grain. In the old order the
mottle passes at every count. The foot grain at 0.25 still shows as fine grain on the plain videos at every count
(section 2).

### Deck time by count

Each count ran in its own interleaved A/B against main 5b8c739aa: `tools/ab-timing/ab_run.sh` of main, 6 rounds after
one warm-up, the exclusive GPU lock, 1920 × 1080, `scripts/temporal-upscale-timing.json` (`scripts/ab3.sh`). The memory
clock read 1258 MHz in every timed sample (`out/ab3-*-clocks.csv`). The resolve's time and the frame span are the median
of the 6 runs' medians, in ms.

| Rays | Resolve, head | Resolve, main | Deck, head | Deck, main | Head minus main |
|---|---|---|---|---|---|
| 32 | 0.265 | 0.052 | 9.126 | 8.765 | +0.361 |
| 32, without the skip | 0.265 | 0.052 | 9.133 | 8.765 | +0.368 |
| 16 | 0.173 | 0.052 | 9.042 | 8.759 | +0.283 |
| 8 | 0.129 | 0.052 | 8.993 | 8.761 | +0.232 |
| 4 | 0.107 | 0.052 | 8.984 | 8.770 | +0.214 |

Main read 8.72 to 8.77 ms in these runs, against 8.453 ms in the orchestrator's A/B 30 minutes earlier (`281D2-ab`).
The lock logs show no overlap with other GPU work. The shift hits every arm alike, so the differences against main in
the same A/B are the numbers to use. The orchestrator's A/B read +0.390 ms for D2 fix at 32 rays. The reflection rays
(+0.087) and the screen probes (+0.042 to +0.058) stay the same at every count, and only the resolve changes.

## 10. Where design D's +0.063 ms in the screen probes comes from

An A/B with step timestamps (`--step-timestamps on`, 6 rounds, the same setup) split the screen probes pass. Arms:
main 5b8c739aa, D2 fix 042e68342, and 042e68342 with the integrate's core correction removed (`float core = 0.0;`,
tree `ab-281d2-nocore`).

| Step | main | D2 fix | No core correction |
|---|---|---|---|
| placement | 0.010 | 0.009 | 0.009 |
| rays | 2.289 | 2.290 | 2.291 |
| cache sweep | 0.034 | 0.034 | 0.034 |
| cache update | 0.333 | 0.335 | 0.335 |
| harmonics | 0.085 | 0.086 | 0.086 |
| filter | 0.109 | 0.110 | 0.110 |
| integration | 0.609 | 0.672 | 0.614 |
| the rest of the pass (temporal) | 0.297 | 0.297 | 0.297 |

The whole +0.063 ms lies in the integration, and the core correction causes it. That correction is the only change
between main and D2 fix in the probes' shaders. It adds a few operations per pixel: `rayCoreWeightOf` and
`min(wide / max(1 − c, 1e-6), 1)`. RADV's shader stats (`RADV_DEBUG=shaderstats`, `out/ab3-stats-*.txt`) differ between
the two builds in one shader only, the integrate. It has 3972 instructions with the correction and 3971 without. With
it, the compiler allocates 144 VGPRs and the GPU runs 10 waves per SIMD. Without it, 120 VGPRs and 12 waves. So the
cost is lost occupancy, not the added arithmetic.

## 11. The register fix: one value across the loops

The correction read `s.roughness` and `wide` at the end of `main`, so both stayed live across the two probe loops. The
fix computes the harmonics' share `min(wide / max(1 − c, 1e-6), 1)` right after `wide`, before the loops, and carries
that one value. The arithmetic is the same, in the same order.

| Build | VGPRs | Waves per SIMD | Integration step (ms) | Deck median (ms) |
|---|---|---|---|---|
| main 5b8c739aa | not read | not read | 0.613 | 8.764 |
| 85bfadb61 | 144 | 10 | 0.671 | 9.137 |
| 85bfadb61 with the fix | 120 | 12 | 0.610 | 9.040 |

The VGPR counts come from RADV's shader stats of the published demo on the deck (`scripts/stats2.sh`,
`out/ab3-stats-*.txt`). The times come from one interleaved A/B with step timestamps: 8 rounds, the exclusive GPU
lock, memory clock 1258 MHz in every timed sample (`out/ab3-vgpr-passes.txt`). The deck falls by 0.097 ms. The
integration step falls by 0.061 ms, and the probe rays step reads 0.016 ms less, which is run noise.

The output is identical to the bit. `scripts/v-R281V.cs` hashed the HDR image of every frame of the doorway walk
(101 frames) and the still (256 frames) at roughness 0.2 and 0.38, in both builds. All 714 hashes match, and the
357 hashes of each run all differ from each other.

## 12. The count by looks, and the final overrun

The cost bar changed for D2: it may go over the 8.6 ms deck budget this once, and the dynamic render scale absorbs the
rest. The rule for the count: the smallest count at which the walk shards, the fringe mottle and the foot grain at 0.2
and 0.25 stay at D2-32's level, within the spread of the 3 noise phases. Head 24d51c716 (fixed byte order, register
fix), phases 0/1/2 (`scripts/curve2.sh`, `scripts/curvesum2.sh`, `out/curve2-table.md`):

| Rays | Shards 0.2 | Shards 0.25 | Mottle 0.2 | Mottle 0.25 | Foot 0.2 | Foot 0.25 |
|---|---|---|---|---|---|---|
| 32 | 4/4/7 | 10/13/5 | 0.0988/0.0986/0.0979 | 0.0531/0.0552/0.0519 | 0.0124/0.0132/0.0128 | 0.0072/0.0076/0.0077 |
| 28 | 4/3/5 | 11/11/2 | 0.0954/0.0938/0.0955 | 0.0528/0.0546/0.0519 | 0.0122/0.0129/0.0128 | 0.0074/0.0080/0.0079 |
| 24 | 3/3/2 | 10/8/2 | 0.0904/0.0885/0.0885 | 0.0503/0.0534/0.0503 | 0.0123/0.0129/0.0127 | 0.0077/0.0083/0.0083 |
| 20 | 6/6/8 | 11/10/3 | 0.0839/0.0824/0.0829 | 0.0500/0.0520/0.0505 | 0.0127/0.0132/0.0129 | 0.0079/0.0083/0.0085 |
| 16 | 5/5/5 | 10/8/4 | 0.0785/0.0776/0.0795 | 0.0498/0.0535/0.0501 | 0.0126/0.0136/0.0130 | 0.0085/0.0087/0.0091 |
| 8 | 8/6/8 | 10/10/6 | 0.0765/0.0749/0.0763 | 0.0498/0.0511/0.0502 | 0.0136/0.0150/0.0145 | 0.0087/0.0094/0.0096 |
| 4 | 27/17/16 | 18/18/12 | 0.0747/0.0732/0.0739 | 0.0525/0.0511/0.0510 | 0.0151/0.0161/0.0160 | 0.0100/0.0103/0.0108 |

The foot grain at 0.25 decides the count. Fewer rays lower the mottle, so the mottle never limits it. "Within the
spread" has two readings:

- The mean of the 3 phases moves from D2-32's mean by no more than D2-32's spread (its largest phase minus its
  smallest). D2-32's foot grain at 0.25 has mean 0.00750 and spread 0.0005. 28 reads mean 0.00777 (+0.0003) and
  passes. 24 reads 0.00810 (+0.0006) and fails. Under this reading the count is 28.
- Every phase stays at or below D2-32's worst phase, 0.0077. At 28 two phases read 0.0080 and 0.0079. Under this
  reading no count below 32 passes.

The plain walk videos put D2-32 on the left and 28 on the right, at roughness 0.2 and 0.25, phase 0
(`media/walk-r51-c32-left-c28-right.mp4`, `media/walk-r64-c32-left-c28-right.mp4`). Frame 100 and a 3× crop of the
doorway's foot show no visible change (`media/walk-r*-c32-c28-f100*.png`).

The final A/B: `tools/ab-timing/ab_run.sh` of main, 10 interleaved rounds after one warm-up, the exclusive GPU lock,
1920 × 1080, the deck. The memory clock read 1258 MHz in every timed sample (`out/ab3-final-clocks.csv`). D is
125c71643 with the register fix of section 11 (120 VGPRs, 12 waves per SIMD). The D2 arms are 24d51c716 with the
skip. The 28-ray arm's tree sets the count's fallback to 28 (`ab-281d2-c28`), so no arm reads an override.

| Arm | Deck median (ms) | Over main (ms) | Resolve (ms) | Reflection rays (ms) | Screen probes (ms) |
|---|---|---|---|---|---|
| main 5b8c739aa | 8.762 | 0 | 0.052 | 0.187 | 3.784 |
| D with the register fix | 8.889 | +0.127 | 0.085 | 0.273 | 3.773 |
| D2 at 28 rays | 9.056 | +0.294 | 0.242 | 0.274 | 3.776 |
| D2 at 32 rays | 9.068 | +0.306 | 0.264 | 0.274 | 3.770 |

After the register fix the screen probes no longer cost more than main's. Main itself read 8.73 to 8.80 ms in this
session, so the overrun over main is the number to use (section 9).

## 13. The final overrun over main 63b4c52f8

This A/B is void as a cost bar. Main 63b4c52f8 has shadow acne on casters with smooth normals, and every arm holds it.
Section 15 has the final A/B against the reverted main a5278e5ef.

Main moved to 63b4c52f8 (#305): the cascades' slope bias applies only on vertices that face the light. It touches only
the shadow pass. b7edc5565 merges it into this branch. The look measures and videos of sections 8 to 12 were taken
against main 5b8c739aa and stay valid, because #305 does not touch reflections.

The A/B: `tools/ab-timing/ab_run.sh` of main, 10 interleaved rounds after one warm-up, the exclusive GPU lock,
1920 × 1080, the deck (`scripts/final63.sh`). Every arm holds #305. The D arm is b7edc5565 with 0 footprint rays:
design D's estimator with the register fix and the byte order, on the same base. The old D tree 125c71643 lacks #304
and #305, so its shadow pass would differ from main's. The D2 arms are b7edc5565 with the skip, with the count's
fallback set to 28 or left at 32. No arm reads an override. The memory clock read 1258 MHz in 130 of the 131 busy timed
samples, and 1124 MHz in one sample at 13 % load at the start of a D2-32 run (`out/ab3-final63-clocks.csv`).

| Arm | Deck median (ms) | Over main (ms) | Resolve (ms) | Reflection rays (ms) | Screen probes (ms) |
|---|---|---|---|---|---|
| main 63b4c52f8 | 8.756 | 0 | 0.052 | 0.187 | 3.780 |
| D (b7edc5565, 0 footprint rays) | 8.896 | +0.140 | 0.086 | 0.273 | 3.777 |
| D2 at 28 rays (b7edc5565) | 9.058 | +0.302 | 0.242 | 0.274 | 3.772 |
| D2 at 32 rays (b7edc5565) | 9.073 | +0.317 | 0.265 | 0.273 | 3.769 |

The classes on b7edc5565: 371 tests, 2 failures, the same two as on 24d51c716 (section "Test classes").

## 14. Why the correct byte order mottles more at 0.2

Every number in this section comes from trees at 79789ce91, which contain main 63b4c52f8 (#305). #305 put shadow acne on
casters with smooth normals. The doorway walk has flat casters, so these reflection measures stand. The bars named here
(mottle 0.0742, side edges 3.7 ± 1 and 11.6 ± 1) are main 5b8c739aa's and the path trace's.

### The mask's two bytes

`scripts/maskstats.py` reads the built mask (`stbn-mask.bin` of `native/stbn.c`) as the core draw reads it: r = √u from
one byte, φ = 2π u from the other (`out/maskstats.txt`).

| Measure | Radial byte | Angle byte | White noise |
|---|---|---|---|
| Mean r² per pixel over 64 frames | 0.4979 to 0.5020 | 0.4980 to 0.5019 | 0.5 |
| Histogram of r, 8 bins | equal to √U in every bin | equal to √U in every bin | √U |
| Correlation with the right neighbour | −0.187 | −0.053 | 0 |
| Correlation with the next frame | −0.445 | −0.185 | 0 |
| Spread of the 3 × 3 mean of r² | 0.052 | 0.092 | 0.096 |
| Quarter bins of u that a 3 × 3 block hits, of 4 | 3.913 | 3.523 | 3.700 |

Both bytes are exactly uniform, so the drawn radius is not too near the center. No inverse of a measured distribution
or rank remap applies, and the draw's mapping stays as it is. The difference is in the structure. The radial byte is
strongly blue in space and time. The angle byte is close to white noise, and its 3 × 3 blocks cover the quarter bins
less well than white noise does.

The cause is in the mask's energy. `pairEnergy` in `native/stbn.c` takes one exponential of the joint distance of the
two bytes:

```c
int da = abs(a0 - a1);
return valueWeight[abs(r0 - r1)][da < 256 - da ? da : 256 - da];
```

where `valueWeight[dr][da]` = 1048576 · exp(−√(dr² + da²) / 256), `dr` = the radial bytes' plain difference (0 to 255),
and `da` = the angle bytes' wrapped difference (0 to 128). The swaps spread the joint point, and the radial axis has
twice the angle's range. The optimizer spent its work on the radial byte.

### Readers of the order

u flows only into `coreHalfVector`. The density comes from the drawn direction (`reflectionDensity`), and the
borrowed weights and the history read the direction and density from the record. No reader assumes either order.

### The fringe follows the angle's structure

`scripts/maps.py` is a stand-in for the fringe: the change between frames of the 15 × 15 box mean of line indicators
(r cos(φ − φ0) > t) and ring indicators (r > t), for maps of the bytes onto the disk (`out/maps.txt`).

| Map | Lines, x > 0.3 | Rings, r > 0.8 |
|---|---|---|
| correct (r radial, φ angle) | 0.0307 | 0.0164 |
| old (r angle, φ radial) | 0.0229 | 0.0344 |
| (a) r radial turned by the golden step, φ angle | 0.0318 | 0.0196 |
| (b2) r radial, φ from a second read's radial byte | 0.0218 | 0.0164 |
| white | 0.0346 | 0.0363 |

A line through the disk moves with the angle. The fringe at 0.2 is such a line: the doorway's side edge cuts the core.
Its frame-to-frame change follows the angle's structure, and the rings follow the radius's structure.

### Radius and angle sources

`scripts/xp5.pl` edits `reflectionNumbersOf` in a tree at 79789ce91 for each source. The second read is
`blueNoiseBytesOf(cell + ivec2(37, 71), drawIndex + 32u)`. `scripts/xrun5.sh` ran the mottle, side edge and shard tests
over noise phases 0 to 2. `scripts/xrun6.sh` ran the side edge test over phases 0 to 4 (the test's new pre-roll) and
b3's mottle and shards.

| Source | Angle from | Radius from | Mottle at 0.2, phases 0/1/2 | Walk edge at 0.2, phases 0 to 4 (px) | Walk edge at 0.1, phases 0 to 4 (px) | Walk shards at 0.2 |
|---|---|---|---|---|---|---|
| base (79789ce91) | angle byte | radial byte | 0.0988 / 0.0986 / 0.0979 | 10.22 to 10.42 | 4.44 to 4.59 | 4 / 4 / 7 |
| (a) golden rotation | angle byte | radial byte + 0.618034 · frame | 0.0943 / 0.0932 / 0.0860 | 10.11 to 10.41 | 4.57 to 4.80 | 7 / 5 / 9 |
| (b) second read | angle byte | second read's radial byte | 0.1073 / 0.0949 / 0.0999 | 10.51 to 11.09 | 4.50 to 4.60 | 4 / 3 / 3 |
| (c) white noise | hash | hash | 0.0818 / 0.0744 / 0.0769 | 10.05 to 10.43 | 4.39 to 4.77 | 10 / 6 / 9 |
| (b2) | second read's radial byte | radial byte | 0.0754 / 0.0681 / 0.0673 | 10.25 to 10.34 | 4.68 to 4.90 | 2 / 6 / 3 |
| (b3) | radial byte | second read's radial byte | 0.0577 / 0.0599 / 0.0627 | 10.62 to 11.05 | 4.68 to 4.97 | 4 / 6 / 3 |

The bounds: a mottle under 0.0742 in every phase, a walk edge of 10.6 to 12.6 px at 0.2, and a walk edge of 4.50 px
or better at 0.1. The orchestrator's first brief said under 4.7 px. No source meets all three. b3 meets the first two
and fails the 0.1 edge in every phase. The base itself reads 4.44 to 4.59 at 0.1, so "4.50 or better" holds for it in
phases 0 and 4 only.

Per phase values are in `out/rep-z-*.txt` (mottle and shards) and `out/rep-e-*.txt` (side edges).

### What the sources show

1. The 0.2 mottle follows the angle's structure. Every source whose angle comes from a strongly blue radial byte reads
   under the bar: b3 0.058 to 0.063, b2 0.067 to 0.075, and the old order 0.057 to 0.071 (section 8). The sources
   that keep the near-white angle byte read 0.086 to 0.107. White noise reads 0.074 to 0.082.
2. The 0.1 walk edge widens whenever the angle comes from the blue radial byte: b2 4.68 to 4.90, b3 4.68 to 4.97, and
   the old order 4.80. This is the fault that section 8 fixed. The sources that keep the angle byte read 4.39 to 4.80.
3. The 0.2 walk edge reaches the bound only when the radius comes from a second read: b 10.51 to 11.09 and b3 10.62 to
   11.05. All other sources read 10.05 to 10.43.

So the angle's structure pulls the two bars in opposite directions. A blue angle quiets the 0.2 fringe and widens the
0.1 edge, in each of the three sources that have one. A regenerated mask with a blue angle byte would likely do the
same, so this record does not propose one. I did not find why a blue angle widens the 0.1 edge.

### The 32 row on the head

The count stays at 32. Phases 0/1/2 on 79789ce91:

| Measure | At 0.2 | At 0.25 |
|---|---|---|
| Walk shards | 4 / 4 / 7 | 10 / 13 / 5 |
| Fringe mottle | 0.0988 / 0.0986 / 0.0979 | 0.0531 / 0.0552 / 0.0519 |
| Foot grain | 0.0124 / 0.0132 / 0.0128 | 0.0072 / 0.0076 / 0.0077 |

The foot lock was 0.0131, taken on 042e68342 with the old byte order. It is now 0.0132, the worst phase at 0.2 on
79789ce91, in phase 1 (`out/rep-foot32-p*.txt`). The test's comment says so. With the new lock the test passes in
all three phases (`out/rep-lock-p*.txt`). The walk shards at 0.3 read 15, 18 and 13. The bound
is main's 64 / 4 = 16, so phase 1 fails. The same case read 17 in a phase of D2 fix 042e68342 with the old byte order,
and 21 in a phase of main 1b6a83776, so the byte order did not cause it.

### What stays failing

On 79789ce91 the 0.2 mottle (0.0988 against 0.0742) and the 0.2 walk side edge (10.32 against 11.6 ± 1) still fail.
No bound was loosened. The choice of a source, or of which bar gives, is the orchestrator's.

## 15. The final overrun over main a5278e5ef

Main a5278e5ef reverts #305 (#309, #310). Its tree equals 5b8c739aa, so the numbers of sections 8 to 12 against
5b8c739aa hold against it. b11c1225f merges it into this branch, and section 14's numbers hold on b11c1225f too,
because the merge changes only the shadow pass back.

The A/B (`scripts/finala5.sh`): `tools/ab-timing/ab_run.sh` of main, 10 interleaved rounds after one warm-up, the
exclusive GPU lock, 1920 × 1080, the deck, no step timestamps. The D arm is b11c1225f with the count's fallback set to
0, so no arm reads an override. The D2 arm is b11c1225f as it is, at 32 rays. The memory clock read 1258 MHz in 98 of
the 105 busy samples (`out/ab3-finala5-clocks.csv`). The other 7 were start-up samples.

| Arm | Deck median (ms) | Over main (ms) | Resolve (ms) | Reflection rays (ms) | Screen probes (ms) | Accumulate indirect specular (ms) |
|---|---|---|---|---|---|---|
| main a5278e5ef | 8.793 | 0 | 0.052 | 0.187 | 3.799 | 0.122 |
| D (b11c1225f, 0 footprint rays) | 8.885 | +0.092 | 0.086 | 0.273 | 3.762 | 0.135 |
| D2 (b11c1225f, 32 rays) | 9.066 | +0.273 | 0.265 | 0.274 | 3.764 | 0.139 |

The footprint rays cost 0.18 ms over D, all in the resolve. The register fix puts both arms' screen probes 0.035 ms
under main's. Main reads 8.793 ms in this session, against 8.453 ms in the orchestrator's earlier A/B, so only the
differences over main carry over.

The classes on b11c1225f: 370 tests, 2 failures, the 0.2 mottle and the 0.2 walk side edge of section 14
(`out/classes-b11c1225f-failures.txt`). The foot test passes with its new lock.

## 16. A balanced mask, and why a blue angle widens the 0.1 walk edge

Every number in this section comes from trees at fdd126e29, which contain main a5278e5ef (the revert of #305). The
bars are main 5b8c739aa's and the path trace's. a5278e5ef's tree equals 5b8c739aa's.

### The balanced mask

`scripts/stbn_balanced.c` is `native/stbn.c` with one change in its value weight: each byte's distance over its own
range, so that both run from 0 to 1. The angle stays on its circle.

```c
valueWeight[dr][da] = llround(1048576.0 * exp(-sqrt((dr / 255.0) * (dr / 255.0) + (da / 128.0) * (da / 128.0))));
```

where `dr` = the radial bytes' plain difference (0 to 255) and `da` = the angle bytes' wrapped difference (0 to 128).
The size, the frame count, the seeds and the 100 million swaps are the same. It runs in 38 s on aleph. The same build of
the unchanged generator wrote the store's mask byte for byte, as a control. `scripts/maskstats.py` and `scripts/maps.py`
read it (`out/maskstats-balanced.txt`, `out/maps-balanced.txt`):

| Measure | Old radial | Old angle | Balanced radial | Balanced angle | White noise |
|---|---|---|---|---|---|
| Mean r² per pixel over 64 frames | 0.4979 to 0.5020 | 0.4980 to 0.5019 | 0.4979 to 0.5020 | 0.4980 to 0.5019 | 0.5 |
| Correlation with the right neighbour | −0.187 | −0.053 | −0.164 | −0.110 | 0 |
| Correlation with the next frame | −0.445 | −0.185 | −0.361 | −0.256 | 0 |
| Spread of the 3 × 3 mean of r² | 0.052 | 0.092 | 0.054 | 0.074 | 0.096 |
| Quarter bins that a 3 × 3 block hits, of 4 | 3.913 | 3.523 | 3.875 | 3.858 | 3.700 |

Both bytes stay exactly uniform, and both are now blue. The fringe stand-in's lines (x > 0.3) fall from 0.0307 to
0.0203, and its rings (r > 0.8) rise from 0.0164 to 0.0177.

### The trees

- **base**: fdd126e29 as it is.
- **K**: the balanced mask for the core draw only. One RGBA8 image holds the main mask in r and g and the balanced
  mask in b and a (`scripts/pack.py`). `blueNoiseCoreBytesOf` reads b and a, and only `reflectionNumbersOf` calls it.
  Every other user reads r and g as before. A control build with the main mask in both halves gave the base's numbers
  exactly.
- **A**: the balanced mask for every user, the production shape: the build embeds it in place of the main mask.
  `scripts/which.py` checks which mask each build embeds.

K and A read the same reflection numbers to the last digit, so the doorway measures do not depend on the mask's other
users.

### The reflection measures

Noise phases 0/1/2 for the mottle, shards and foot grain, and phases 0 to 4 for the side edges (`scripts/yrun.sh`,
`out/rep-y-*.txt` and `out/rep-ye-*.txt`):

| Source | Mottle at 0.2 (≤ 0.0742) | Walk edge at 0.2 (10.6 to 12.6 px) | Walk edge at 0.1 (≤ 4.7, mean ≤ 4.50) | Walk shards at 0.2 | Foot grain at 0.2 | Foot grain at 0.25 |
|---|---|---|---|---|---|---|
| base | 0.0988 / 0.0986 / 0.0979 | 10.22 to 10.42 | 4.44 to 4.59, mean 4.53 | 4 / 4 / 7 | 0.0124 / 0.0132 / 0.0128 | 0.0072 / 0.0076 / 0.0077 |
| balanced (K and A) | 0.0646 / 0.0641 / 0.0557 | 10.60 to 10.93 | 4.59 to 4.80, mean 4.71 | 5 / 9 / 6 | 0.0118 / 0.0122 / 0.0121 | 0.0074 / 0.0074 / 0.0073 |
| b3 (section 14, 79789ce91) | 0.0577 / 0.0599 / 0.0627 | 10.62 to 11.05 | 4.68 to 4.97 | 4 / 6 / 3 | not read | not read |

The balanced mask passes the 0.2 mottle and the 0.2 walk edge. It fails the 0.1 walk edge: 4.75, 4.78 and 4.80 px in
phases 0 to 2, and a mean of 4.71. The still edge at 0.1 does not move: 4.86 to 4.87 px on the base, 4.85 on the
balanced mask. Other changes: the mottle at 0.25 falls from 0.0531 / 0.0552 / 0.0519 to 0.0456 / 0.0460 / 0.0381, and the
walk shards at 0.3 fall from 15 / 18 / 13 to 8 / 11 / 10, under their bound of 16. The balanced mask is not adopted, and no bound moved.

The plain walk videos, base left and balanced right, phase 0: `media/walk-r26-base-left-balanced-right.mp4` (0.1)
and `media/walk-r51-base-left-balanced-right.mp4` (0.2).

### The mask's other users

| User | Shader | What it reads | Tests | Base against A |
|---|---|---|---|---|
| The reflection rays' core draw | `screen_trace.glsl`, `reflectionNumbersOf` | the angle byte as φ, the radial byte as r | the doorway measures above | above |
| Contact occlusion | `contact_occlusion.comp` | the angle byte as the slices' turn, the radial byte as the steps' offset | `ContactOcclusionRenderTests`, 19 pass on both | change in one draw 0.006013 to 0.006163; on the groups' edges 0.006469 to 0.006413, beside them 0.006356 to 0.006209; the foot's open share within 1 % |
| The specular short-history fix's turn | `accumulate_spatial.comp` | the radial byte | `ShortHistoryFixRenderTests` | equal outputs. Under the spread box the fix does not run for specular light. |
| The output's dither | `tonemap.glsl` | the radial byte | `OutputDitherTests` | equal outputs |
| The mask itself | | both | `BlueNoiseMaskTests`, 3 pass on both | |
| Committed reference images | the final output | | `LitPuffRenderTests`, `ModelRenderTests`, `OutlineRenderTests`, `Fsr3UpscalerTests` | all pass. FLIP means: puffs-lit 0.009553 to 0.009609, model-parts 0.004682 to 0.004972, frame-outlines 0.008829 to 0.008884, fsr3-pattern equal |

148 tests ran in each tree (`scripts/users.sh`, `out/users-diff.txt`). No user regresses past its test. Contact
occlusion's change in one draw rises 2.5 %, inside its test's bound. Main's whole-lobe draw also reads the angle byte as
φ, but this branch replaces it with the core draw.

### The 0.1 walk edge goes through the spread box

The first suspect was that a blue angle narrows the box, which then pulls the history harder toward a blurred centre.
The measures say the opposite.

1. **With the box off, the masks give equal edges and equal mottle.** The box-off trees add 10³⁰ to the box's half
   width in `accumulate_temporal.comp`, so the clamp and its anti-lag never act (`out/rep-yo-*.txt`):

   | Box off, phases 0 to 4 | Walk edge at 0.1 (px) | Walk edge at 0.2 (px) | Mottle at 0.2 |
   |---|---|---|---|
   | base | 5.62 to 5.72 | 10.05 to 10.11 | 0.144 to 0.161 |
   | balanced | 5.61 to 5.75 | 9.85 to 9.98 | 0.146 to 0.162 |

   The box takes the base's 0.1 walk edge from about 5.7 px to 4.5 px: it removes the walk's lag. Without it the
   mask changes neither the edge nor the mottle. So the mask reaches both bars only through the box.

2. **Under the blue angle, the box is wider on the edge's bright side, and the clamp acts less.** `scripts/R281T.cs`
   reads the accumulation trace (layers 5 to 7) across the 0.1 side edge on walk frames 80 to 100
   (`out/trace/*-r26.txt`). Offsets are pixels from the edge, positive on the bright side:

   | Offset (px) | Half width, base | Half width, balanced | Share clamped, base | Share clamped, balanced |
   |---|---|---|---|---|
   | +10 | 0.020 | 0.040 | 0.000 | 0.000 |
   | +8 | 0.045 | 0.064 | 0.018 | 0.000 |
   | +6 | 0.107 | 0.111 | 0.104 | 0.000 |
   | +4 | 0.211 | 0.240 | 0.063 | 0.002 |
   | +2 | 0.468 | 0.503 | 0.061 | 0.022 |

   Over 0 to +12 px, the clamp acts on 5.3 % of the pixels per frame on the base and on 1.8 % (phase 0) and 2.1 %
   (phase 1) on the balanced mask. The box's half width is `spreadSigmas` times the larger of the filtered sample's
   spread and its noise history. The resolve's per-sample spread is larger there on the balanced mask: 0.069 against
   0.055 at +4 px, and 0.0065 against 0.0029 at +10 px.

3. **The still edge does not move, because a still view has no lag.** The box's width matters only where the history
   lags, so only the walk edge changes.

4. **The box's width comes from an estimate that misses most of the real error.** At the still pose after the walk,
   over 64 frames, each pixel's sample varies by a measured standard deviation. The resolve claims a spread of
   √(Σ ω² (ℓ − m)²) / Σ ω, which treats the rays as independent. On the bright shoulder (+4 to +12 px) the claimed
   spread is 0.12 to 0.27 of the measured deviation, on both masks alike. At the edge itself it is 0.5 to 0.8. So the
   box's width on the shoulder depends on which rays happen to cross the edge, and the mask changes that on the walk. I
   did not find why the balanced mask's claimed spread rises on the walk but not at the still pose.

So the cause is in the box, not in the choice between the bars. The base's sharp 0.1 walk edge rests on a box that its
spread estimate leaves narrow on the shoulder. The balanced mask widens the box there on the walk, and the walk edge
keeps more lag. The 0.2 mottle also reaches the mask only through the box (point 1), but these traces do not show how.

### The proposed fix: size the box by the sample's measured noise

Set the box's half width from the filtered sample's measured frame-to-frame deviation, not from the resolve's plug-in
ray spread. The evidence for it:

- The plug-in spread is 0.12 to 0.27 of the real error on the shoulder, and it changes with how the mask places rays.
- The mask reaches both bars only through the box (point 1), and on the walk it does so through the box's width (point 2).

With a width that follows the real noise, the mask no longer sets the box. The remaining trade between lag and mottle
becomes one parameter, `spreadSigmas`, set by measure. This is a proposal: it is not built or measured, and
`spreadSigmas` would need retuning against both bars.

### Still open

The walk shards at 0.3 read 15 / 18 / 13 on the base against a bound of 16, and 8 / 11 / 10 on the balanced mask. Their
cause is the next step after the mask work.

## 17. A box sized from measured noise (#312): no spreadSigmas passes

This section builds section 16's proposal and measures it. The result is negative on every tree and both masks, so no
bound moved and the branch's code does not change. The patch stays in `scripts/box/patch.py` and runs only in research
trees.

### The form

The patch keeps two running moments of the filtered sample's luminance in the noise history image (now rgba32f: r the
claimed-spread history, g the frames since motion, b and a the moments). The moments go through the same reprojection as
the noise history. So they hold only where the reprojection holds, and the exposure ratio rescales them as it rescales
the slow history.

```glsl
moments = mix(lastMoments, vec2(sampledLuminance, sampledLuminance * sampledLuminance),
    1.0 / clamp(sinceMotion + 1.0, 1.0, MomentFrames));
...
float measured = sqrt(max(moments.y - moments.x * moments.x, 0.0));
float deviations = held ? max(filtered.spread, noise.r) : measured;
```

where

- `moments` = the running mean of the filtered sample's luminance (x) and of its square (y).
- `sinceMotion` = the frames since #300's hold last restarted the history (a new history or a hit on a moved surface).
- `MomentFrames` = the longest window of the running mean, in frames.
- `measured` = the measured frame-to-frame standard deviation of the filtered sample's luminance.
- `held` = true inside #300's hold, where the moments have just restarted and hold too few frames.
- `deviations` = the box's half width in standard deviations, before `spreadSigmas` and the misregistration term.

The moments restart where #300's hold restarts the history, so a moved hit leaves no stale variance. In the hold the box
falls back to the claimed spread. Out of it, no per-frame decision feeds the moments: the clamp reads them but does not
write them.

Two windows were tried. V1 (`MomentFrames` = `NoiseFrames`, 32) let the 0.1 halo reach 400 at `spreadSigmas` 1.5 on
phase 0, against 211 on main. Its long window keeps the variance of the walk's last position after the reflection moves,
so the box stays wide on the moving edge. V2 (`MomentFrames` 4) follows the edge and is the form measured below.

### The curve on #281's tree

On da2121767 with the balanced mask. Mottle and shards at phases 0 to 2, the walk edges at phases 0 to 4.

| spreadSigmas | 0.1 walk edge (≤ 4.7) | 0.2 walk edge (10.6 to 12.6) | Walk shards 0.2 / 0.25 / 0.3 (≤ 16) | Mottle 0.2 (≤ 0.0742) | Foot 0.2 (≤ 0.0132) |
|---|---|---|---|---|---|
| 0.375 | 4.43 to 4.75 | 11.28 to 12.30 | 25 to 37 / 20 to 32 / 21 to 29 | 0.171 to 0.196 | 0.0152 to 0.0154 |
| 0.75 | 4.77 to 5.05 | | 35 to 38 | 0.142 to 0.159 | |
| 1.5 | 5.42 to 5.61 | 11.1 to 11.5 | 30 to 36 / 22 to 27 / 13 to 24 | 0.084 to 0.096 | 0.0098 to 0.0100 |
| 3 | 5.61 to 5.74 | 9.85 to 9.98 | 6 to 9 / 0 to 1 / 1 to 6 | 0.080 to 0.087 | 0.0075 |

The 0.1 edge needs a narrow box and the mottle needs a wide one. They do not meet: the edge passes only at 0.375, where
the mottle is 2.3 times its bound. The binary search stopped there.

### Main's tree on both masks (#312's gate)

On main a5278e5ef's tree. `old` is main's current mask, `bal` is #311's balanced mask, `fix` is the V2 box. `off` sets
`spreadSigmas` to 1e9, which turns the clamp off. Phases 0 / 1 / 2, and five phases for the 0.1 walk edge. The 0.1 edge
column is the worst phase.

| Tree | spreadSigmas | Trail (≤ 0.0015) | Door lag (≤ 0.4068) | Still shards 0.2 (≤ 16) | Walk shards 0.2 (≤ 16) | 0.1 walk edge (≤ 4.7) | Mottle 0.2 |
|---|---|---|---|---|---|---|---|
| old | | 0.0014 / 0.0014 / 0.0014 | 0.396 / 0.394 / 0.397 | 1 / 1 / 1 | 11 / 12 / 18 | 4.71 | 0.034 to 0.038 |
| old fix | 0.375 | 0.0020 / 0.0028 / 0.0026 | 0.715 / 0.723 / 0.737 | 115 | 90 / 108 / 99 | 4.89 | 0.098 to 0.103 |
| old fix | 1.5 | 0.0055 / 0.0056 / 0.0057 | 0.374 / 0.373 / 0.373 | 153 | 76 / 87 / 83 | 5.55 | 0.063 to 0.068 |
| old fix | 3 | 0.0078 / 0.0077 / 0.0080 | 0.627 / 0.626 / 0.632 | 38 | 12 / 13 / 9 | 5.71 | 0.048 to 0.056 |
| old fix | off | 0.0277 / 0.0286 / 0.0291 | 0.574 / 0.572 / 0.575 | 0 | 2 / 14 / 15 | 5.72 | 0.046 to 0.053 |
| bal | | 0.0017 / 0.0016 / 0.0017 | 0.417 / 0.422 / 0.421 | 17 / 17 / 17 | 17 / 16 / 20 | 4.72 | 0.029 to 0.031 |
| bal fix | 0.375 | 0.0025 / 0.0021 / 0.0039 | 0.680 / 0.661 / 0.674 | 100 | 139 / 112 / 116 | 4.62 | 0.088 to 0.094 |
| bal fix | 1.5 | 0.0063 / 0.0061 / 0.0067 | 0.378 / 0.382 / 0.376 | 152 | 104 / 112 / 130 | 5.76 | 0.056 to 0.058 |
| bal fix | 3 | 0.0090 / 0.0090 / 0.0093 | 0.618 / 0.622 / 0.624 | 32 | 7 / 12 / 12 | 5.76 | 0.048 to 0.055 |
| bal fix | off | 0.0297 / 0.0304 / 0.0307 | 0.574 / 0.572 / 0.576 | 0 | 9 / 5 / 11 | 5.78 | 0.046 to 0.053 |

The still shards do not change with the phase, so one number stands for all three. `scripts/box/msum.md` holds every
column, the foot grain and the failed test names.

Every fixed row fails the gate on both masks. The failures:

- 0.375: trails, door lag, still and walked shards, and the mottle test. On the old mask also the 0.1 edge.
- 1.5: trails, still and walked shards, and the 0.1 edge.
- 3: trails, door lag, still shards, the 0.1 edge, the mottle test and the walked edge-error test.

Main's own tree fails some of its own bounds off the default phase: the foot grain at phases 1 and 2 (0.0211 and 0.0213
against 0.0200), the walked shards at 0.2 in phase 2 (18), and the 0.1 side edge in phase 3 (4.71).

### What causes the still shards at 0.2

A still has no lag, so the box's clamp is the remaining suspect. The `off` rows confirm it: with the clamp off, the still
shards are 0 on both masks. With main's claimed-spread box they are 1 on the old mask and 17 on the balanced one.
So the balanced mask's still shards come from the clamp, through the claimed spread that the mask changes. The
measured-moment box makes them much worse: 32 to 153. A likely reason, not traced: on a still, sparse sparkles leave
little variance in the moments, so the box closes and clamps the pixels darker than the truth.

The clamp is still needed: with it off, the trails reach 0.028 (19 times the bound) and the 0.1 walk edge reaches 5.7 px.

### Videos

`media/walk-r26-main-left-boxfix15-right.mp4` and `media/walk-r51-main-left-boxfix15-right.mp4`: the walk at
roughness 0.1 and 0.2, phase 0, on main a5278e5ef's tree with main's mask. Main is on the left, the box fix at
`spreadSigmas` 1.5 on the right. `media/walk-r26-main-left-boxfix0375-right.mp4` and
`media/walk-r51-main-left-boxfix0375-right.mp4` show the fix at 0.375. In each fixed video, bright sparkles stay on the
floor around the lamps and the door's reflection.

### Conclusion

A box sized from the measured noise is not the fix. Main's claimed-spread box is closer to the gate on both masks. The
balanced mask's still shards come from that box's clamp, so a fix for #311 must change what the clamp does to a single
bright frame. A change to the box's width does not fix them. The 0.3 walk shards pass on the balanced mask (8 / 11 / 10,
section 16), so their cause was not chased.

## 18. Mask v1 again: the block rays' draw carries the 0.2 mottle

#311 is parked and #312 is closed, so ad10c926b returns this branch to main's mask v1. 317da2e1b merges main 5948bfa00
(#313). #320 reverted #313, and 86b14ee90 merges main cd27886c2, whose engine tree equals a5278e5ef.

All runs in this section use `scripts/rep.sh` (the doorway tests) with the `P300_PREROLL` noise phases. Their numbers are
the same on 5948bfa00 and on a5278e5ef: main 5948bfa00's doorway readings equal a5278e5ef's to the last digit, because
the doorway walk has flat casters. The diagnosis trees were built on 2dcc9f6b8 (main 5948bfa00). The candidate tree
was built on 86b14ee90 (main cd27886c2).

### D2 on 5948bfa00 against main

Worst of phases 0 to 4 (`out/r18/rep-g-*`). The bounds are those of #281 and #300.

| Measure | Bound | Main 5948bfa00 | D2 317da2e1b |
|---|---|---|---|
| Mottle at 0.2 | ≤ 0.0742 | 0.0393 | 0.0994 (fails) |
| Walk side edge at 0.2 (px) | 10.6 to 12.6 | 10.56 to 10.77 | 10.22 to 10.42 (fails) |
| Walk side edge at 0.1 (px) | ≤ 4.7 | 4.71 | 4.59 |
| Walk shards at 0.2 / 0.25 / 0.3 | ≤ 16 | 18 / not run / not run | 9 / 13 / 18 (0.3 fails) |
| Still shards at 0.2 | ≤ 16 | 2 | 1 |
| Door edge lag | ≤ 0.4068 | 0.3993 | 0.3183 |
| Foot grain at 0.2 | ≤ 0.0132 (lock) | 0.0220 | 0.0132 |
| Trail on the dark floor | ≤ 0.0015 | 0.0015 | 0.0013 |

The classes on 317da2e1b: 371 tests, the same 2 failures as section 15 (the 0.2 mottle and the 0.2 walk edge). Main
5948bfa00 passed all 376 of its own. The 0.38 walk's grain off the edges reads 0.0028 on D2. Main's test of that walk
reads the whole floor, 0.0039.

### Which part carries the mottle

Each row changes one thing. Phases 0 to 2 unless the row says 0 to 4.

| Variant | Mottle at 0.2 | Door lag | Foot at 0.2 | Walk edge 0.1 (px) | Walk edge 0.2 (px) |
|---|---|---|---|---|---|
| D2 (phases 0 to 4) | 0.096 to 0.099 | 0.308 to 0.318 | 0.0124 to 0.0132 | 4.44 to 4.59 | 10.22 to 10.42 |
| The rays alone, c = 1 | 0.126 to 0.129 | | | | |
| Footprint turn frozen per pixel | 0.098 to 0.100 | 0.310 to 0.314 | 0.0126 to 0.0130 | 4.49 to 4.58 | 10.33 to 10.45 |
| Footprint share 0.25 | 0.097 | 0.393 to 0.400 | 0.0156 to 0.0160 | 4.38 to 4.49 | 10.47 to 10.73 |
| Footprint share 1.0 | 0.080 to 0.084 | 0.353 to 0.363 | 0.0113 to 0.0120 | 4.47 to 4.54 | 10.04 to 10.27 |
| 0 footprint rays | 0.082 to 0.087 | 0.457 to 0.458 | 0.0190 to 0.0203 | 4.38 to 4.49 | 9.89 to 9.98 |
| 16 footprint rays | 0.078 to 0.080 | 0.404 to 0.408 | 0.0126 to 0.0136 | 4.47 to 4.54 | 10.21 to 10.31 |
| Distinct blocks, share 0.5 | 0.089 to 0.090 | 0.353 to 0.356 | 0.0120 to 0.0125 | 4.49 to 4.56 | 10.22 to 10.35 |
| Distinct blocks, share 1.0, 8 / 16 / 32 rays | 0.070 to 0.073 / 0.073 to 0.078 / 0.078 to 0.083 | 0.46 / 0.42 to 0.43 / 0.36 | 0.0156 / 0.0142 / 0.0120 | 4.42 to 4.54 | 9.88 to 10.22 |
| b3 on own rays only (0 to 4) | 0.095 to 0.100 | 0.309 to 0.319 | 0.0121 to 0.0131 | 4.49 to 4.57 | 10.20 to 10.48 |
| b3 on block rays only (0 to 4) | 0.060 to 0.070 | 0.344 to 0.354 | 0.0119 to 0.0123 | 4.69 to 4.95 | 10.63 to 11.10 |
| b3 on all rays (0 to 4) | 0.058 to 0.070 | 0.344 to 0.354 | 0.0120 to 0.0124 | 4.68 to 4.97 | 10.62 to 11.05 |
| Swapped bytes on block rays (0 to 4) | 0.058 to 0.069 | 0.333 to 0.341 | 0.0122 to 0.0128 | 4.74 to 4.90 | 10.59 to 11.07 |
| b3, second read in the same frame, on block rays (0 to 4) | 0.060 to 0.071 | 0.335 to 0.352 | 0.0120 to 0.0125 | 4.60 to 4.79 | 10.78 to 10.89 |

`b3` is section 14's source: the angle from the radial byte, the radius from a second read's radial byte 32 frames on.
"Distinct blocks" takes each footprint block once (`scripts/dd/patch.pl`). The footprint's 32 Vogel points fall on a
few blocks at 0.2, so D2 counts some blocks several times.

What the rows show:

1. The core rays carry the mottle. With the rays alone it rises to 0.13. The probes' share damps it.
2. The footprint's size and count move along one trade. More rays make the resolve's claimed spread smaller, so the
   box closes, the lag falls and the mottle rises. No share or count meets both the mottle and the door lag.
3. The block rays' draw sets the mottle. A blue angle on the block rays alone gives the same mottle as on all rays.
   The own rays' draw changes nothing. A blue angle also moves the trade: at the same lag, the mottle is 0.06 against
   0.08.
4. The same block draw widens the 0.1 walk edge, by the box's width (section 16). Every blue source tried does so.

A spatial filter on the core's rays cannot remove this mottle by itself. The measure is the change of a 15 × 15 mean,
and a filter narrower than 15 px keeps that mean. The footprint variants changed the mottle only through the box.

### The candidate: b3 on the block rays

`scripts/dd/block.pl b3` on 86b14ee90 (`out/r18/rep-d8-cand-*`, `out/r18/classes-d8-cand-failures.txt`). Phases 0 to 4:

| Measure | Bound | Candidate | Pass |
|---|---|---|---|
| Mottle at 0.2 / 0.25 | ≤ 0.0742 | 0.0596 to 0.0695 / 0.0448 to 0.0501 | yes |
| Walk side edge at 0.2 (px) | 10.6 to 12.6 | 10.63 to 11.10 | yes |
| Walk side edge at 0.1 (px) | ≤ 4.7 | 4.69 / 4.75 / 4.95 / 4.86 / 4.75 | no |
| Walk shards at 0.2 / 0.25 / 0.3 | ≤ 16 | 11 / 11 / 14 | yes |
| Still shards at 0.2 | ≤ 16 | 2 | yes |
| Door edge lag | ≤ 0.4068 | 0.3544 | yes |
| Foot grain at 0.2 | ≤ 0.0132 | 0.0123 | yes |
| Trail on the dark floor | ≤ 0.0015 | 0.0014 | yes |

The classes: 370 tests, 1 failure, `ABlocksReflectionRayReadsTheMaskAtTheBlockAndNotAtItsChosenPixel`. That probe
checks the base source's numbers, so it would change with the source. The 0.1 side edge test passes at its default
phase 0 (4.69), and the held lag and turning-light tests pass. The second mask read costs one texel fetch per block ray.

### Pictures and cost of the candidate

All against main cd27886c2. The candidate is 363cc0251 with `scripts/dd/block.pl b3`.

Videos, main left and the candidate right, game speed (`scripts/dd/vids2.sh`):

- `media/walk-r26-p2-main-left-b3-right.mp4`: roughness 0.1, phase 2, where the candidate's walk edge reads 4.95 px.
- `media/walk-r51-p0-main-left-b3-right.mp4` and `media/walk-r64-p0-main-left-b3-right.mp4`: roughness 0.2 and 0.25,
  phase 0.
- `media/walk-r26-p2-d2-left-b3-right.mp4` and `media/walk-r26-p2-main-left-d2-right.mp4`: D2 against each, to tell D2's
  own look from the candidate's. The grey haze around the lamps at 0.1 is D2's, and the candidate does not add to it.

`scripts/dd/edgecrop.py` reads the 10 to 90 % width of the door reflection's two side edges in every walk frame, over
the 80 rows above the reflection's foot (`out/r18/edge-r26-p2-widths.txt`). Over frames 20 to 119 the mean is 4.45 px
on main, 4.49 px on D2 and 4.55 px on the candidate. The candidate's largest excess over main is at frame 79: 4.87 px
against 4.44 px. `media/edge-r26-p2-f079-main-left-b3-right.png` is that frame's left side edge, 80 × 110 pixels at 3 ×
nearest neighbour, main left.

The interleaved A/B (`scripts/dd/ab4.sh`): `tools/ab-timing/ab_run.sh`, the deck at the default 2/3 render scale, 10
rounds after one warm-up, the exclusive GPU lock. Per-run frame medians:

| Arm | Mean (ms) | Standard deviation (ms) | Range (ms) | Over main (ms) |
|---|---|---|---|---|
| main cd27886c2 | 8.765 | 0.012 | 8.750 to 8.780 | 0 |
| D2 363cc0251 | 9.082 | 0.014 | 9.057 to 9.105 | +0.317 |
| Candidate | 9.082 | 0.026 | 9.046 to 9.115 | +0.317 |

The pass medians (`out/r18/ab-cd27886c2-passes.txt`): resolve +0.213 ms, reflection rays +0.088 ms, accumulation
+0.017 ms and screen probes −0.013 ms over main, the same on both D2 arms. Section 15 read D2 +0.273 ms over a5278e5ef.
The resolve and the rays read the same now, and the screen probes' saving reads 0.013 ms against 0.035 ms then.

### What a spread for stratified rays would need

The box should read the standard deviation of the resolve's estimate Σ ω ℓ / Σ ω over the draws. Today it reads
√(Σ ω² (ℓ − m)²) / Σ ω, which equals that only for independent rays and overstates it for draws that the mask
stratifies. The inputs would come from the resolve's own sums split by the draw's strata, for example the spread
between the sub-means of the own ray, the four nearest blocks and the footprint. Through the box's half width it could
move the 0.1 and 0.2 walk edges, the door lag, the held lag, the trails and the 0.2 mottle. Not built.

## 19. The glow at roughness 0.1 against the path trace

The 0.1 walk video showed a broad soft glow on the floor around the lamps and the doorway on D2 with b3, and none on
main. The pose is roughness 0.1, noise phase 2, walk frame 79, on the production tree of #281 (5aa68b372 plus D2 and
b3 everywhere, before its first commit) and on main 5aa68b372, whose engine is cd27886c2's. The path trace is #247's
tracer (`pt268/pt`, 16384 rays per pixel) on the branch's scene dump of the same pose.

![main, branch, path trace](media/glow-r26-p2-f079-main-head-pt.png)

All three panels take one frozen exposure: scene radiance × 0.5328 (−0.91 stops), then y = x / (1 + x) and gamma 1/2.2.

![glow profiles](media/glow-profile-r26-p2-f079.png)

The mean luminance of rows 240 to 279 beside the doorway's reflection (columns 264 to 373), by the distance from its
edge, both sides averaged:

| Roughness | Image | 3 to 10 px | 10 to 30 px | 30 to 60 px | 60 to 100 px | 100 to 150 px |
|---|---|---|---|---|---|---|
| 0.1 | main | 0.11281 | 0.00112 | 0 | 0 | 0 |
| 0.1 | branch | 0.12014 | 0.00501 | 0.00214 | 0.00052 | 0.00010 |
| 0.1 | branch, no probe tail below 0.15 | 0.11514 | 0.00062 | 0 | 0 | 0 |
| 0.1 | branch, tail read from the cells around the core | 0.12053 | 0.00529 | 0.00230 | 0.00059 | 0.00013 |
| 0.1 | path trace | 0.07816 | 0.00545 | 0.00092 | 0.00031 | 0.00007 |
| 0.2 | main | 0.66532 | 0.34892 | 0.15711 | 0.03773 | 0.00707 |
| 0.2 | branch | 0.46570 | 0.08795 | 0.02842 | 0.00687 | 0.00129 |
| 0.2 | path trace | 0.41637 | 0.06493 | 0.01171 | 0.00380 | 0.00098 |

The doorway's reflection itself reads 2.78 at 0.1 and 2.45 at 0.2.

- The branch's glow has the path trace's width: both fall to the noise at the same columns. Main draws no tail at all.
- At 30 to 100 px it is 1.5 to 3 times the path trace's light, at most 0.1 % of the reflection's level.
- The cause is the probes' tail. c is 0.9933 at 0.1, so 0.67 % of the reflection is the probes' read. Below roughness
  0.447 the probes' read of the whole lobe and of the core are the same cells' read around the dominant direction, so
  the tail repeats the core's light, spread over the 14° cells. With no tail below 0.15 the glow goes. A tail read
  from the cells around the core, with the core's directions weighted out, is 5 to 30 % brighter, because those cells
  also see the wide doorway.
- The path trace also draws a streak below each lamp (peak 0.08 at rows 186 to 199), which both main and the branch
  miss (0.005 to 0.008). That is outside #281.

The orchestrator kept the tail (2026-12-13) and amended #281 criterion 2: the glow is no wider than the path trace's,
and up to 3 times its brightness 30 to 100 px from the doorway's reflected edge, at most 0.1 % of that reflection's
level. The PR's gate report takes the still and the profile again on its head.

`scripts/glow/` holds the dumps (`dumps.sh`, `r51.sh`), the still (`still.py`), the table (`prof3.py`) and the chart
(`chart.py`, run with a Python that has numpy and matplotlib).

## Test classes

On 24d51c716, `scripts/classes.sh` ran GlossyFloorRenderTests, RoughReflectionEdgeTests, ScreenProbeRenderTests,
ScreenTrace*, Reflection*, UniformSkyReflectionTests and BrightOpeningReflectionTests: 370 tests, 2 failures. Both are
the 0.2 cost of the byte order (section 8):

- `ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid(51)`: mottle 0.0988 against 0.0742.
- `ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo(51)`: walk side edge 10.32 px against 11.6 ± 1.

On D2 fix 042e68342 the same classes had 369 tests and 5 failures: the foot test at 0.2, 0.25 and 0.3 (since locked at
0.0131, section 2), the 0.25 contact (since bounded at 6.22 px, section 3) and the 0.1 side edge (since fixed, section
8). Main 5b8c739aa passed all 385 of its own tests in those classes.

## Scripts

`scripts/` holds the screening (`xp.py`, `xrun.sh`, `xsum.sh`, `rep.sh`), the bar (`bar.sh`, `classes.sh`), the media
(`vid.sh`, `framecrop.py`) and the foot grain studies (`footcrop.py`, `footplat.py`, `footpt.py`). They write under the
session scratchpad `281D2/`. The pose and walk dumps go through `pt268/dump.sh` and the research dump patch of
`docs/research/issue-268-path-trace/scripts/`.
Round 3 added `maskstats.py` and `maps.py` (the mask's bytes and the fringe stand-in), `xp5.pl` (the radius sources),
and `xrun5.sh` and `xrun6.sh` (their runs).
Round 4 added `stbn_balanced.c` (the balanced generator), `pack.py` and `which.py` (the core-only mask and its check),
`yrun.sh`, `users.sh` and `outs.py` (the measures and the users' tests), `R281T.cs` and `trace-run.sh` (the clamp trace)
and `vidbal.sh` (the videos).Round 5 added `scripts/box/`: `patch.py` (the measured-moment box, applied to a research tree), `sweep.sh` and `sum.sh`
(the curve on #281's tree), `msweep.sh`, `m2.sh` and `msum.py` (main's tree on both masks, summary in `msum.md`) and
`vids.sh` (the videos). Their reports are in `out/box/`.
Round 6 added `scripts/dd/`: `patch.pl` (distinct footprint blocks), `kind.pl` and `block.pl` (a mask source per ray
kind), `d1.sh` to `d8.sh` and `g1.sh` (the runs) and `dsum.sh` (the summary lines). Their reports are in `out/r18/`.

## Final gate evidence

PR #324 merged D2 with the b3 block rays into main at c62b19407, and #281 is closed. The pictures of its last gate are in
`media/final/`. "Main" in them is main 5aa68b372, the base of the final gate. "Head" is the PR head before the speck fix
(8b5a9a304), and "fix" is the merged shaders (PR head 5cee4d60a).

- `foot-r64-f100-4x-main-head-fix.png` and `foot-r64-f101-4x-main-head-fix.png`: the doorway's foot at roughness 0.25,
  walk frames 100 and 101, at 4×. The head's row of dark specks along the contact line is gone in the fix.
- `fade-r64-f100-3x-main-fix.png`: the reflection's fade above the foot at roughness 0.25, frame 100, at 3×.
- `glow-r26-p2-f079-main-head-pt.png` and `glow-r26-profile.png`: the lamp glow at roughness 0.1 (noise phase 2, frame
  79) beside the path trace, and its brightness profile.
- `walk-r51-p0-main-left-head-right.mp4` and `walk-r64-p0-main-left-head-right.mp4`: the walks at roughness 0.2 and
  0.25, main left, fix right, at game speed.

`media/final/films/` holds frames of two demo films, each arm at one frozen exposure taken from main's auto exposure.
Every frame has three full-size PNGs: main 5aa68b372, head 5cee4d60a, and the signed difference (head minus main,
display luminance, gain 8: grey zero, warm brighter, cool darker).

| Frame | Exposure | What the difference shows |
|---|---|---|
| Boarding 30 | −4.7952 stops | The floor beside the figure is brighter (the exit's reflection). The hull underside above the door is darker (a sharper reflection of the ground's shadow). |
| Boarding 90 | −5.7689 stops | The shadowed ground is brighter in broad smooth patches. Main's grey haze at the right is gone. The ship's underside has sharper reflected detail. |
| Boarding 155 | −6.1647 stops | The stairs do not change. The floor at their foot has a soft streak of reflected light, and the left wall a soft fan of the floor's shadow edge. |
| Deck 20 | +0.3444 stops | No visible change. 0.00 % of pixels differ by more than 2 levels. |
| Deck 100 | +0.3523 stops | No visible change. 0.00 % of pixels differ by more than 2 levels. |

The `*-pair.png` crops put main above head at full size: the doorway floor and hull at boarding 30, the ground and
ship at boarding 90, and the stairs and left wall at boarding 155. None of the frames shows acne, specks, seams or
light leaks.
