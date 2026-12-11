# More bounces for the screen probes from a world-space hash grid cache (#227)

The screen probes of #223 give one bounce of light. A probe's ray meets a surface, and that hit takes only the direct light of the lamps, the sun and the glow. So a place that gets most of its light after two or more bounces stays too dark. This work adds a radiance cache in world space, stored in a hash grid. A probe ray's hit adds the light that its surface received in earlier frames, and each frame adds one more bounce.

No Unreal Engine source code was read or used for this work.

## The situation check

Before the build, this section names the situation that GI-1.0 was made for and compares it with ours.

Source: Boissé and others, "GI-1.0: A Fast and Scalable Two-Level Radiance Caching Scheme for Real-Time Global Illumination", AMD, 2022 (arXiv 2310.19855), and its code in AMD's Capsaicin (`src/core/src/render_techniques/gi1/`, MIT).

### What GI-1.0 was made for

| Aspect | GI-1.0 |
|---|---|
| Scenes | Four test scenes of 99 thousand to 9.0 million triangles (section 5, table 1): a gas station, a flying world and two kitchens. The paper does not give their light counts. Its direct light samples many lights through a world-space light grid and ReSTIR reservoirs (section 2.3), so it expects scenes with too many lights to loop over. |
| Hardware | Radeon RX 6900 XT and RTX 3080 at 1080p, DXR 1.1. Total GI time 1.9 to 3.1 ms on the AMD card, of which "caching and sampling" takes 1.0 to 1.7 ms (table 1). |
| Ray budget | A quarter of a ray per pixel for the screen probes. |
| Quality target | No path-traced reference and no metric. The paper accepts "small amounts of noise", a darkening bias from its simple ReSTIR, ringing in dark areas, and low-frequency boiling (sections 2.3.1, 2.4.3, 3.1). It states no limit for leaks or flicker. |
| Systems it depends on | Its own spatiotemporal denoiser per pixel (section 2.4.3), probe reprojection and a hysteresis blend of the probes (2.1.1, 2.1.4), a 7 × 7 probe blur (2.1.6), and world-space ReSTIR with a light grid for the hits' direct light (2.3). |
| What the cache stores | Outgoing radiance at the probe rays' hits, keyed by the hit's position and the ray's direction, both quantized (2.2.1). Capsaicin quantizes the direction to a lattice of 5 steps per axis. A cell's size grows with its distance from the eye in steps of powers of two. |
| What fills a cell | The lit hits of the probe rays, blended over frames (2.2.3). The hit's light is the reprojected light of the last frame's screen where that works, else light sampling (2.2.4). |
| Its multiple bounces | "Temporal radiance feedback": a hit that the last frame saw on screen takes that frame's lit pixel, which already held its indirect light. Section 6.1 says that this "only really works when the contributing reflector is visible inside the previous frame", and that interiors suffer. |
| Leaks | The paper names the cause: a cell merges near places and parallel directions (2.2.2). It adds the bit `ray length < cell size` to the key, which fixes its example. It does not claim to remove leaks in general. |

### Our situation

| Aspect | Tertius |
|---|---|
| Scenes | Ship interiors and halls with tens of lights. The direct pass loops over every light exactly (`directLight`), with shadow maps, and #223's hits use the same loop. |
| Hardware | RX 9060 XT on aleph (RADV), with Vulkan ray query. The budget is 8.6 ms for the whole frame at 2/3 render scale (1280 × 720 for a 1080p output). #223's probes and their ray scene cost about 2.2 ms. The exit cabin draws in 7.5 ms and the deck in 7.9 ms. |
| Ray budget | 64 rays per 16 × 16 tile, so a quarter of a ray per render pixel, the same as GI-1.0's. |
| Quality target | Looks good and stays still. The user rejects leaks through walls, blotches, and blocks at the size of a cell (the light volume failed this way with cells of 0.25 to 1 m). The path trace of #208's study is the reference for the exit cabin. |
| Systems it depends on | No denoiser beyond the probes' own filters: the spatial filter of the probe cells, the spherical harmonics, and the pixels' temporal history of at most 12 frames. |
| The scenes that need more bounces | Interiors. The exit cabin's back room and the orbit cabin's floor get their light from surfaces that are often off screen or behind the camera. |

### What applies to us, and why

1. **The data structure applies.** A hash table of cells that are allocated when a hit first needs them and freed when no hit reads them for some frames. Each cell's size grows with its distance from the eye in steps of powers of two. This fits our scenes. The memory follows the surfaces that the rays meet, not the volume of the scene. The light volume's grid needed a box around the eye and lost the light at its border (#208).
2. **GI-1.0's multiple bounces do not apply.** Its feedback works only where the reflecting surface was on screen in the last frame. Our dark places are interiors whose reflecting surfaces are often behind the camera. So our cells trace their own rays. Each cell keeps one point on its surface, and a few rays from that point each frame gather the light that reaches the surface. A hit of those rays reads the cache in turn, so each frame adds one bounce, on screen or off.
3. **GI-1.0's reason to cache a hit's direct light does not apply.** GI-1.0 caches because its many lights make the direct light of a hit noisy and costly. We have tens of lights. Our hits compute their direct light exactly each frame, as in #223. So the cache holds only the indirect light, as irradiance on the cell's surface. The direct light stays sharp, with its shadows, and only the second and later bounces are blurred to the size of a cell.
4. **GI-1.0's key does not meet our leak rule.** Its key is a position and a ray direction. A cell at the foot of a thin wall holds the floor on both sides of the wall, and rays of one direction meet both. GI-1.0 tolerates such leaks. We do not. Our key is the position, the side of the surface (its normal, in one of 26 directions), and a slot, and every read checks the cell's point by a short ray. See "Design".
5. **Its denoiser does not apply, and we need none for the cache.** A pixel never reads the cache. Only the probe rays' hits read it, and each probe averages 64 rays over many cells before its own filters. So the blocks of the cells and their noise go through the same filters as #223's light.
6. **The cost scales with our sizes.** GI-1.0's cache update takes part of 1.0 to 1.7 ms at its scene sizes. Our update rays are a few per cell, and the active cells number some tens of thousands in a cabin. The rays of #223 cost about 5.7 µs per thousand rays with hit lighting (1.3 ms for 230 thousand). So a budget of about 50 thousand update rays costs about 0.3 ms. The time of each new step is measured under "Cost".

Verdict: GI-1.0's hash grid applies as a store. Its way of getting more bounces and its key do not apply to our interiors and our leak rule. We fill the cells with their own rays and guard every read with a ray.

## Design

TODO: filled as the build goes.
