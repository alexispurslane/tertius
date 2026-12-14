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
