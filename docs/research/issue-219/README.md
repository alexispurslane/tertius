# Window lights: the Earth's light through the orbit cabin's windows, without noise (#219)

In the orbit cabin, almost all the light is the sunlit Earth, seen through windows. The screen probes of #223 find that light only when one of their rays happens to pass through a window, and a window is smaller than one of a probe's 64 direction cells. So the ceiling shows blotches 50 to 150 px wide that change in every frame. The hash grid cache of #227 brings the light to the floor, but the ceiling's light is a first bounce, and the probe rays must still find it.

This work removes the noise at its cause: no estimate depends on a rare ray through a window.

No Unreal Engine source code was read or used for this work.

## Terms

- A window: an opening in a wall with a glass pane, between the room and what lies outside. In the scenes, every window is a pane of glass, and the ray scene of #223 leaves glass out, so a ray passes through the opening.
- The front of a window: the side that faces the room. Its light goes into the room.
- A window's outside radiance: the light that arrives at the window from outside, by direction. For the orbit cabin that is the Earth and black space. For the exit cabin's cockpit it is mostly the station's sunlit hull, 50 to 110 m away.
- The change between frames: the mean luma change between consecutive frames (ffmpeg `signalstats` YDIF, 0 to 255) over a crop, at a fixed exposure, as #223 measured it.

## Two designs

### Design A: window lights in the direct pass

Each window becomes a light of the direct pass, a rectangle like the rect lights, with LTC and shadows. Its radiance is its outside radiance in each direction, which many rays per window measure, all through the window. Every receiver shares that measurement, so the light on the ceiling is smooth and has no noise per probe. A probe ray that reaches a window counts nothing there, because the light already holds that light, as a lamp's panel that holds its rect light does today.

### Design B: portal sampling in the probes

Each probe sends part of its rays at points on the windows, and combines them with its cosine rays by multiple importance sampling. Every probe then finds every window that it can see, with exact occlusion and the real outside radiance.

### What each costs here

The facts that decide between them:

| Fact | Where it comes from |
|---|---|
| The orbit cabin has 18 windows: 8 in the port wall, 9 in the starboard wall, and one 6 × 2 m in the nose. | `DemoScenes.Windows` |
| The exit cabin (the shuttle in demo-exit) has 21 panes: 5 in the cockpit and 16 in the cabin. The cockpit panes are quads, not rectangles. | `DemoScenes.Shuttle.Glass` |
| A rect light's shadow takes 6 tiles of the shared atlas, one cube face each, because no one cone holds its whole front. The atlas holds 64 tiles. | `ShadowTiles.TilesOf`, ARCHITECTURE.md, "Local shadows" |
| The orbit cabin's 5 ceiling panels and the airlock's lamp already take 36 tiles. | `DemoScenes.CeilingPanelLight` |
| A probe ray's hit and a cache update's hit run the direct pass's light loop. Where no tile holds a light, the hit traces one shadow ray per light. | `ray_hit.glsl`, `rayLightVisibility` |
| The probes trace about 230 thousand rays per frame at 2/3 render scale. With hit lighting they take 1.3 ms. | #223's README, "Cost" |
| The deck has the 21 panes of the parked shuttle in view, and its frame takes about 8.47 ms with #228, against the budget of 8.6 ms. | #227's README, "Cost" |

So design A as stated does not fit:

1. Shadows. The 18 windows of the orbit cabin need 108 tiles, and only 28 are free. Without tiles, a window's light has no shadow at a pixel. Constraint 5 (people and crates shadow the light) fails.
2. The hits. Every probe hit and cache hit would loop over the windows too. Where tiles do not hold a window, each hit traces a shadow ray toward it: up to 18 rays for each of 230 thousand hits.
3. The deck. The shuttle's 21 window lights would join the light list wherever their reach touches the view, and the deck has no time to spare.

Design B fits the cost, because it takes part of the 64 rays that a probe traces now. But a sampled estimate keeps noise in proportion to the share of rays that a probe can give each window. It also needs the cache: the floor takes its light off the window-lit ceiling, through the cache's cells, and each cell traces one ray per two frames. A cell's estimate of the windows would need portal rays of its own. And the cells of a probe's octahedral map are means of the rays inside them, so a portal ray's sample must go into its cell with a weight that keeps both estimates fair.

### The choice: design A's light, gathered where the probes gather

The design built here keeps design A's model of the light and moves the place where it is summed:

- A window is a light. Its outside radiance is measured once per window by rays that start on the window and leave through it: 256 rays per window per frame, one per texel of a map of the outward hemisphere, averaged over the frames. Every receiver shares that map. That is design A's measurement, and it holds the hull of the exit cabin's cockpit as well as the Earth.
- A probe sums each window's light in closed form: the window's solid angle in small patches, each patch's radiance from the map, projected onto the probe's spherical harmonics. That gives the same smooth light as the direct pass would, with no ray that must find the window by chance.
- A probe traces visibility rays toward points on its brightest windows, so a person or a crate between the probe and the window shadows its light. Where nothing blocks the window, the rays all pass, and the light is exact. Only a partial shadow has noise, at the probes' resolution.
- Each cache cell adds the windows' irradiance at its anchor in the same way, with one visibility ray to one window chosen by its light. So the floor takes the ceiling's window light as a bounce.
- A probe ray or a cache ray that meets a window from the room's side counts nothing, because the window's light already holds what lies beyond it. A ray from outside passes through the pane, as before. This is how a lamp's panel holds its rect light now (`glowSent`): a source sends its light once.

Why not per pixel, as design A says: a pixel's own sum would need a shadow for each window at each pixel, and the tiles do not fit (above). The light through a window is a broad, soft light. The probes resolve it at 16 × 16 pixels, as they resolve the same light today, and their resolution is enough for it.

Why not design B: its noise falls, but it does not go away. Each probe would have to find the windows again in every frame, with a share of its rays. With design A's measurement, the probe only checks whether each window is blocked, and an open window gives the same light in every frame.

The cost falls only on the scenes with windows. A probe or a cell behind a window skips it after one test of its side. (Commit 667cba707 said that the deck then has no windows. That is wrong: the eye on the deck stands in front of the 10 windows of the shuttle's far side. "Design" below gives the deck's real cost.) The maps cost 256 rays per window per frame: 5,376 rays for the shuttle's 21 panes, against the probes' 230 thousand.

### The situation check

Portal sampling comes from offline path tracing: Bitterli and others, "Portal-Masked Environment Map Sampling" (EGSR 2015), samples an environment map behind portals for a path tracer that takes hundreds of samples per pixel. Its outside is an environment map at infinity. Ours is geometry at 50 m to 400 km, and a probe has 64 rays. That situation differs from ours on both counts, which is one more reason for design A's shared measurement.

The window light here is no technique from a paper. It is the light model of this engine applied to an opening: a source sends its light once, and the hits of rays do not count it again.

## Design

<!-- The built design, the pictures and the measurements follow as the work goes on. -->
