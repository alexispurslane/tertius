# #235: casters thinner than the shadow bias

The cascades' slope-scaled bias moved every caster face back by 2.5 times its depth change per texel. Under a low sun this is many texels of depth. A caster thinner than that along the light either leaks light behind itself or shadows its own lit face:

- Main until #235 biased every face. The star's light passed the inner edge of a closed box of walls 10 cm thick, and the screen probes gathered it without bound.
- #305 left the faces away from the light unbiased. The box closed, but the boarding film's pad, a slab 2 cm thick that lies on the yard's slab, shadowed its own top in stripes. #310 reverted #305.

No rule on the caster side fixes both cases, because the depth map does not know a caster's thickness. So the fix moves the comparison to the receiver.

## The model

The cascade filter is the same 4 × 4 bilinear comparisons one texel apart, computed with exact weights over 5 × 5 texels from nine gathers (`filteredCascade` in `shadows.glsl`).

1. Each texel toward the light compares against the receiver's own plane at the texel's center. The map holds the depth of the covering caster at that center, so a caster's far face lies its full thickness behind the plane and shadows nothing.
2. Each texel away from the light compares against the receiver's own depth. Past a crease, such as the foot of a sunlit wall behind a lit floor, the plane passes behind the wall. With the plane on every texel, the floor in front of the wall darkened by 12% at 315 m.
3. The cascades' casters take a slope-scaled bias of 0.5 (`ShadowBias.CascadeSlopeBias`). It keeps that floor lit where the filter reaches the wall's face across the crease, and it is too small to move a face past a wall 10 cm thick. The tiles keep 2.5.
4. The plane's slope is clamped at a tangent of 20, about 87° from the light.
5. The normal offset stays. The plane passes through the lookup, so the offset keeps each comparison a texel's slope clear of the receiver's own face. Without it, the shadow's edge stepped at the cascade seams under a sun 12° up.

ter-kn1d removed an earlier receiver-plane term that every tap used. At a grazing light that plane, lifted by the normal offset, passed under a wall that stands on the receiver. Here the plane serves only the texels toward the light, and `AShadowReachesTheBaseOfAWallOnAFloorThatTheSunGrazes` passes.

## The plane cannot leak

Only the taps toward the light compare against the plane. Over every place of the lookup within its texel and every direction of the plane's slope, those taps weigh at most 0.6248 of the filter. `lightOutsideShadow` gives no light up to a lit fraction of 5/8 (`DoubtfulLitFraction`). So where every tap away from the light sees a caster, a plane of any slope lights nothing. This matters for hair: a fiber takes full light from a sun in its card's plane, where the plane's slope is at its clamp. `AHairCardEdgeOnToTheSunKeepsTheShadowOfACasterInFrontOfIt` holds this with a caster 6 texels toward the sun, at cosines of 0.1 and 0.03. It still passed with every tap toward the light lit whatever the map held, also with the fraction lowered to 1/2, and it failed with every tap lit (shown 0.0985 against a bound of 0.002). So the clamp guards only against acne.

## The sweeps

The bias of the casters, with the clamp at 20:

| Bias | Shadow tests | Closed box |
|---|---|---|
| 0 | The floor 1.5 m in front of a sunlit wall at 315 m is 2% darker than without the wall (0.521 against 0.541, bound 0.01) | Pass |
| 0.25, 0.5, 1.0 | Pass | Pass |
| 1.5 | The shadow's edge steps by 27 m at the third seam under a sun 12° up | The star lights a pixel inside |
| 2.0 | The same step | The star lights a pixel inside, and the probes gather 0.026 |

The clamp of the plane's slope, with the bias at 0.5:

| Clamp | Result |
|---|---|
| 1 | Acne on lit ground, the thin slab and the smooth sphere |
| 2 | Acne on lit ground at 8°, the thin slab at 8° and the smooth sphere |
| 5, 10, 20, none | Every shadow test and the closed box pass |

## Tests

| Test | Main a5278e5ef | 63b4c52f8 (#305) | Fix |
|---|---|---|---|
| `AThinSlabOnAFloorUnderALowSunDoesNotShadowItsTop`, changed lit pixels of 53,750, sun 8° / 15° | 77 / 0 | 27,502 / 26,063 | Pass |
| `ASmoothSphereUnderALowSunDoesNotShadowItsLitSide`, changed lit pixels, sun 10° / 25° | 707 / 859 | 88 / 321 | Pass |
| `ASunInFrontOfAStepLightsItsCreasesWithoutAcne`, changed lit pixels of 43,596, sun 10° / 20° | 209 / 85 | not run | Pass |
| `ASunBehindAStepLeavesTheCreaseAtItsFootInShadow` | Pass | not run | Pass |
| `TheStarLightsNoPixelInsideAClosedBox`, lit pixels | 11 | 0 | 0 |
| `AHairCardEdgeOnToTheSunKeepsTheShadowOfACasterInFrontOfIt`, cosine 0.1 / 0.03 | Pass | not run | Pass |

The bound of the three pixel tests is one in a thousand of the lit pixels. In the thin slab's test only the slab casts, and only in the image, so its own far face is the one thin caster. Main's 77 pixels on the slab lie along its sunlit side edge, and its pixels on the step lie at the riser's crease and the nose.

![The thin slab under a sun 8° up: main, #305 and the fix](pictures/thin-slab-8deg-main-305-fix.png)

Two reference images changed, and in both the fix removes acne that main showed. The lamp's box over the lit puffs (`puffs-lit.png`) had dark mottle along its sunlit top edge. The red box of the two-part model had mottle on its long front face, and its RADV reference is now `model-parts.driveridmesaradv.png`, beside the shared MoltenVK one. Each picture shows main above the fix, enlarged four times.

![The lamp's box over the lit puffs: main above the fix](pictures/puffs-lit-box-main-fix.png)

![The two-part model's red box: main above the fix](pictures/model-parts-box-main-fix.png)

## Films

| Film | Tree | Level | Grain | Step | Flicker |
|---|---|---|---|---|---|
| Boarding, floor | main | 57.25 | 0.641 | 2.353 | 2.398 |
| Boarding, floor | fix | 57.21 | 0.646 | 2.353 | 2.379 |
| Deck, floor quarter | main | 80.44 | 0.897 | 0.599 | 0.0291 |
| Deck, floor quarter | fix | 80.44 | 0.897 | 0.600 | 0.0293 |

![The boarding film, frame 120: main, #305 and the fix](pictures/boarding-frame120-main-305-fix.jpg)

![The deck, frame 100: main and the fix](pictures/deck-frame100-main-fix.jpg)

The orbit cabin's 24 views, 12 level and 12 looking down, differ from main's by a mean of 0.13% to 0.84% of full scale at frame 19 after each turn. The changes are the screen probes' transient. In level view 0, the patch of light at the foot of the right wall, which #305's path trace showed to be an engine error, is dimmer on the fix.

![The orbit cabin, level view 0: main and the fix](pictures/orbit-level0-main-fix.jpg)

## Cost

The deck A/B ran 8 interleaved runs of each tree through `tools/ab-timing/ab_run.sh` at 1920 × 1080. The GPU frame span without the capture pass was 8.503 ms on the fix and 8.562 ms on main, −0.059 ms, within the noise. The direct light pass took 0.386 ms against 0.389 ms. Other work on the machine held the load average near 100 at the start, which slowed the first runs of both trees, so the medians carry the result. The memory clock behaved the same in both: in every run, 3 to 5 of its samples every 0.5 s stood at 1258 MHz and the rest at 96 MHz.
