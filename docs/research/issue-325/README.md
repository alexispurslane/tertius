# #325: shadow the sun and the star with rays, not with a biased depth map

This document starts with the situation check that the brief asks for. The check comes before the build. The results, the costs and the answers to the issue's open questions follow it as the work produces them.

## Terms

- A cascaded light is a far light (the sun or a star) that has a cascade set (`CascadeSet` slot). Main shadows it with four depth maps along its direction.
- The hard ray shadow is one hardware ray from a surface point toward the center of the light's disc. It gives 1 where nothing blocks the ray and 0 where something does.
- The blocker distance is the distance in m from the surface point to the hit of that ray.
- The light's angular radius α is the half-angle of the light's disc seen from the surface. The Sun at Earth's distance and the test star have α = 0.00467 rad (0.267°).
- The penumbra width is the width of the band in which the visible share of the disc goes from 0 to 1. For a straight edge and a receiver square to the light it is 2 · α · (blocker distance), which is 0.93 cm per meter of gap between the caster and the receiver.

## The situation check

| Technique | The situation of its source | Our situation | Verdict |
|---|---|---|---|
| A ray query toward the light from each shaded point (Vulkan `VK_KHR_ray_query`, the inline rays of DXR 1.1) | Real-time ray tracing on RTX-class GPUs, for scenes of any size. The visibility is exact. It needs no bias other than a small offset of the ray's origin. | The probes and the reflections already build a ray scene every frame: 0.31 ms on the deck (bottom levels 0.214 ms, top level 0.096 ms). It holds every placed caster under mask bit 2. Hardware rays are allowed, and the floor is an RTX 3060-class GPU. | Adopt. The faults of #235, #305, #313 and #319 all come from the depth comparison. A ray has no texels, no filter reach and no slope bias. |
| A penumbra whose width follows the blocker distance: PCSS (Fernando, NVIDIA, 2005) and its ray form in NVIDIA's SIGMA shadow denoiser (2021) | PCSS: shadow maps of one area light, a blocker search in the map, the GPUs of 2005, and a target of plausible contact hardening. SIGMA: one ray per pixel toward a random point of the light's disc, then a dedicated spatial and temporal denoiser that reads the hit distance. It serves AAA games at 1080p to 4K on RTX GPUs, and its target is the converged reference. | The sun and the star have α = 0.00467 rad, so most penumbrae are thin: at 5 m from the eye one render pixel at 2/3 scale covers about 0.8 cm, so a gap under 2 m gives a penumbra under 2 pixels. We have no shadow denoiser. FSR 3.1 is an upscaler with a history, not a denoiser. The gate rejects new grain and boil, measured against each pixel's running mean. | Adopt the width rule. Reject the random disc point. One ray toward the disc's center gives a hard result with no noise. A deterministic filter then averages the hard result over a disc on the receiver's plane, whose radius is α times the blocker distance. For one straight edge, that average equals the visible share of a disc light, so the softness follows physics. Where two penumbrae overlap it is an approximation. |
| The shadow terminator offset (Hanika, "Hacking the Shadow Terminator", Ray Tracing Gems II, 2021) | Path tracers with coarse meshes and smooth vertex normals, where a shadow ray from the flat triangle meets the mesh's next triangle near the terminator. | The G-buffer holds no triangle vertices at a pixel, which the method needs. The demo's casters are flat-shaded boxes and smooth hulls of moderate density. | Do not adopt now. The ray starts 1 cm plus 1 mm per meter of distance off the surface along its geometric normal, as the probes' shadow rays do. The boarding film's shuttle hull is the test of whether the terminator shows. |
| Cascaded shadow maps (main) | Rasterized depth maps, fixed cost per caster and per cascade, a filter of fixed reach in texels, and a depth bias that must cover that reach. | The deck draws four cascades for 0.61 ms, and the direct pass filters 16 taps per pixel. The bias that the filter needs moves a thin wall's lit face behind its far face (#235). | Keep only as the fallback for a device without ray queries (`RayShadows` off). |

### Cost at our sizes

The cascades' cost grows with the casters and the cascades. The rays' cost grows with the pixels and, slowly, with the triangles in the ray scene. At our sizes the deck pays 0.61 ms for the cascade maps, and the ray scene's build is already paid for the probes. So the ray shadow has about 0.6 ms on the deck before it costs more than main, if it replaces every reader of the cascades. The measured costs follow below.

## The design

Every reader of a cascaded light's maps reads a ray instead:

1. The ray scene pass moves to the start of the frame, after the deform pass, so that the environment faces, the direct pass and the forward passes can trace it. It builds whenever ray shadows are on, also with the probes off.
2. A new pass traces one hard ray per render pixel and cascaded light toward the light's center, and keeps the blocker distance. A second pass filters the hard result over the receiver's plane with the penumbra's radius. The direct pass and the corner pass of key and fill read the filtered result at their pixel.
3. The transparent pass, the fringes, the lit puffs, the environment faces and the probes' hits trace one hard ray where they read a cascade now.
4. The cascade maps are not drawn. The far shadows (the spheres) keep their hand-over at the maps' reach of 2 km, which the rays cover.

## Results

### The first caster, not the nearest

The trace ends each ray at the first caster that the hardware finds (`gl_RayFlagsTerminateOnFirstHitEXT`), not at the nearest one. The blocker distance is then at least the nearest caster's distance. It is larger only where two casters at different distances block one pixel's ray. There the penumbra is wider than physics gives.

| Scene | Nearest caster: trace, ms | First caster: trace, ms |
|---|---|---|
| Deck | 0.241 | 0.095 |
| Exit cabin | 0.557 | 0.147 |

(A/B m1, main 9bc2028ae against both variants, 5 interleaved runs per tree.)

The difference images between the two variants are in the films section below.

### The penumbra filter gives a lit pixel its share

The first filter averaged the hard result only around shadowed pixels. A lit pixel next to a shadow kept the value 1, so the penumbra had only its dark half. The new test `AShadowsEdgeIsSharpAtTheCastersFootAndWidensWithTheGapAsTheSunsDiscMakesIt` measured a 10 to 90% width of 2.54 cm where physics gives 4.03 cm, at 2 m of gap (α = 0.012 in the test). Main's cascades gave 6.7 cm at the caster's foot, where physics gives a sharp edge.

The filter now works in two steps:

1. The search. A shadowed pixel keeps its own penumbra radius (α times its blocker distance). A lit pixel takes the radius of the shadowed neighbor whose penumbra reaches furthest past it.
2. The filter. 24 Vogel taps cover an ellipse on the receiver's plane: the radius across the light's direction, and the radius divided by the cosine along it. Each tap goes back to a pixel through the frame's projection. Taps that are off-screen, off the receiver's plane or on another surface are skipped.

The radius is clamped to 12 pixels of footprint. Under half a pixel the hard result stays.

### Two checks skip the filter's work

- The trace marks each 8 × 8 pixel tile as holding lit pixels, shadowed pixels or both. The filter skips its search for a pixel whose 5 × 5 tiles around it are all lit or all shadowed.
- A 16-tap agreement check ends the search early where every tap agrees.

### Cost

Interleaved A/B, 5 runs per tree, 1920 × 1080 output at 2/3 render scale, aleph RX 9060 XT RADV. Main is 1a07c1736. The branch is 40133830e (before the tile check). Both A/B trees read the shared cooked Blue Danube content (`content/tertius.demo/bin/assets/blue-danube`, cooked with BC7 and BC5 DDS maps by `tools/blue-danube-assets/setup.sh` after #360 and #376; all ten models and Earth were current before both A/B runs).

| Scene | Main, ms | Branch, ms | Change, ms |
|---|---|---|---|
| Deck | 8.872 | 8.723 | −0.149 |
| Exit cabin | 9.544 | 9.358 | −0.186 |
| Orbit cabin | 8.694 | 8.700 | +0.007 (within the noise) |

The split by pass, branch against main, ms:

| Pass | Deck | Exit cabin | Orbit cabin |
|---|---|---|---|
| Shadow maps | −0.585 | −0.569 | −0.056 |
| Sun shadows: trace | +0.104 | +0.168 | +0.079 |
| Sun shadows: filter | +0.055 | +0.056 | +0.048 |
| Screen probes: rays | +0.217 | +0.089 | +0.004 |

The orbit cabin draws only 0.058 ms of cascade maps on main, so the rays have little to save there. Its trace and filter add 0.127 ms, so the split predicts about +0.07 ms. The three A/B runs measured +0.102, +0.070 and +0.007 ms, with the same split each time. The rest of the spread is in passes that this branch does not change. The probes' sun ray per hit costs +0.004 ms in the orbit cabin, so it does not explain the orbit's cost. On the deck it costs +0.217 ms, and the deck still saves 0.149 ms net.

The tile check came after this A/B. Its own A/B (1c06b0798 against the same main) gave:

| Scene | 1-minute load on 32 threads | Change, ms | Filter, ms, before and after the tile check |
|---|---|---|---|
| Deck | 29 to 77: the totals do not count | | 0.055 to 0.037 |
| Exit cabin | 3 to 4 | −0.218 (main 9.497, branch 9.279) | 0.056 to 0.029 |
| Orbit cabin | 38 to 48 | +0.027 (within the noise) | 0.048 to 0.021 |

Memory: under ray shadows the cascade maps are a placeholder of the least size, 256² texels per cascade. That is 1 MiB per cascaded light in place of 64 MiB at the default 2048 (`UnderRayShadowsTheCascadeMapsTakeTheLeastSize`). The ray shadows add three images of the largest render size, each with one layer per cascaded light: the blocker distance (R16F), the share (R8) and the tiles (R32UI, one texel per 8 × 8 pixels).

### The tests that hold thin, closed and convex casters

Each test fails on main's cascades and passes with the rays. The film column names the film that shows the same case in the demo.

| Case | Test | Film |
|---|---|---|
| A thin slab's top under a low sun | `AThinSlabOnAFloorUnderALowSunDoesNotShadowItsTop` | Deck |
| Ground just below a thin caster under a high sun | `GroundJustBelowAThinCasterUnderAHighSunIsInItsShadow` | Deck |
| A thin rod near the camera that moves in 1 cm steps (#7) | `AThinCastersShadowNearTheCameraIsAnEvenDarkLineAtEveryStepOfItsMove` | Pad (the pilot's legs over the stair) |
| A closed box on a lit floor (#235) | `TheInsideOfAClosedBoxOnALitFloorStaysDark`, `TheStarLightsNoPixelInsideAClosedBox` | None: no film holds a closed box. The boarding room has a door. |
| A smooth convex caster under a low sun | `ASmoothSphereUnderALowSunDoesNotShadowItsLitSide` | Boarding (the shuttle's hull) |
| A stair of blocks, lit from the front (#313, #319) | `ASunInFrontOfAStairOfBlocksLightsTheFootOfEachRiserWithoutAcne` | Boarding and pad (the boarding stair) |
| A step, lit from the front and from behind | `ASunInFrontOfAStepLightsItsCreasesWithoutAcne`, `ASunBehindAStepLeavesTheCreaseAtItsFootInShadow` | Boarding and pad |
| Lit ground | `LitGroundHasNoAcne` | Deck |
| The penumbra's width | `AShadowsEdgeIsSharpAtTheCastersFootAndWidensWithTheGapAsTheSunsDiscMakesIt` | Boarding (the railing's shadow on the hull) |

### The films, main against the branch

Each film is a headless take at 1920 × 1080 and 60 frames per second, with a fixed exposure: boarding −5.043 stops, deck −0.04, orbit ceiling −2.389354, pad the demo's default. A difference image is |main − branch| times 4, at full size. "Changed pixels" counts the pixels whose largest channel differs by more than 8 of 255 levels.

| Film | Mean difference, levels | Changed pixels | What differs |
|---|---|---|---|
| Boarding | 3.87 | 21.0% | The room is brighter on the branch, by 8 levels in the first second and 2 levels after. Outside, the railing's shadow on the hull is sharp where main blurred it. |
| Deck | 0.34 | 0.02% | Shadow edges only. |
| Orbit ceiling | about 0.5 | 0.03% | Nothing visible. |
| Pad | 3.70 | 4.3% | The pilot's shadow on the stair is sharp, and it breaks at each step. The sun patches under the shuttle have sharp edges where main blurred them. |

The boarding room's brighter light is closer to physics. A scene dump of boarding frame 30 from each tree, traced by `tools/pathtrace` (`cam`, 1024 samples per pixel), gives the mean HDR luminance of two wall windows:

| Window, render pixels | Path trace | Main | Branch |
|---|---|---|---|
| Left wall, 60,200 to 300,500 | 6.21 | 5.67 (−8.6%) | 6.55 (+5.4%) |
| Right wall, 960,200 to 1240,500 | 5.46 | 4.80 (−12.1%) | 5.71 (+4.5%) |

The room takes its light from the sunlit pad that its door shows. On main, the probes' hits read the cascades. The likely cause, which this work did not isolate, is that the cascades' bias and filter darken lit ground near the shadows' edges, so the room gets less of the pad's light. The branch overshoots the trace by about 5%, and main undershoots it by 9 to 12%.

### The first caster against the nearest, in the films

| Film | Changed pixels, nearest against first |
|---|---|
| Boarding | 0.024% (worst frame 0.057%) |
| Deck | 0 |
| Orbit ceiling | 0 |
| Pad | 0.17% (worst frame 0.42%) |

The worst frame's difference image shows thin lines along the hull's panel edges and nothing a viewer can see at game speed.

### Boil

- Sunlit still, 5 seeds (0, 37, 101, 211, 503), deviation from each pixel's running mean: main 0.00024 to 0.00032, branch 0.00021 to 0.00022.
- Orbit ceiling film, `docs/research/issue-243/scripts/boil_windows.py` on crop 1200:300:360:0, 7 windows: main 0.419 ± 0.009, branch 0.426 ± 0.005. The difference is within the error. The visible threshold is about 0.48.

### Crops

In each image the cascades are on the left (`RayShadows` off, main's model) and the rays on the right. The test scenes are drawn at 640 × 360 and shown at twice their size, pixel for pixel. The film crops are at full size.

| Image | What it shows |
|---|---|
| `images/closed-box.png` | `TheInsideOfAClosedBoxOnALitFloorStaysDark`, the view from inside the box after 240 frames, with probes. The cascades let light in (#235). The rays keep it black. |
| `images/thin-slab.png` | `AThinSlabOnAFloorUnderALowSunDoesNotShadowItsTop` at 8° of sun: the cascades darken the slab's lit top. |
| `images/stair-blocks.png` | `ASunInFrontOfAStairOfBlocksLightsTheFootOfEachRiserWithoutAcne` at 10° and 20°: the cascades draw teeth along each riser's foot (#313, #319). |
| `images/thin-rod.jpg` | `AThinCastersShadowNearTheCameraIsAnEvenDarkLineAtEveryStepOfItsMove`, step 0: the cascades break the rod's shadow into facets (#7). |
| `images/boarding-railing.jpg` | Boarding frame 120, main left: the railing's shadow on the hull. |
| `images/pad-stair.jpg`, `images/pad-floor.jpg` | Pad frame 200, main left: the pilot's shadow on the stair, and the sun patches under the shuttle. |
