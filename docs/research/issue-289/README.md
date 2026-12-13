# Issue #289: the probes borrow the reflection rays

Issue #289 asks whether the screen probes gain when they also take the reflection rays of the screen tracer, by the
rule of #284. This record holds the situation check, written before any build, and then the measurements.

## Terms

- A cell is one square of a probe's 8 × 8 equal-area octahedral map (`screen_probe.glsl`). It covers 4π / 64 =
  0.196 sr, a square of about 25° on a side (CellAngle, 0.443 rad). The map lies in the frame's axes, so about 32
  cells lie above a probe's surface.
- A cell's light is the sum of its rays' light over the density of all the probe's rays at each ray's direction,
  over the cell's solid angle (`screen_probe_trace.comp`). The harmonics need that unbiased sum (#242).
- A block ray is the reflection ray of one 2 × 2 pixel block, from one chosen pixel of the block
  (`screen_trace_block_rays.glsl`). Its record holds its light, its hit distance, its direction and the density
  with which its pixel drew it. A probe's tile of 16 × 16 pixels holds 64 blocks.
- The core of a reflection lobe is the half vectors within 7.2° of the normal (#281, `reflection_core.glsl`). The
  rays draw only from the core. In directions, the core is a cone of about 14.4° around the mirror direction at
  normal view, 0.197 sr, about one cell.
- A borrowed ray is a block ray of the probe's tile that the probe counts as one of its own rays, by the balance
  heuristic over the probe's own density and the senders' densities (#284's rule).
- The share of cells reached is, for one probe, the number of its cells above its surface where at least one
  borrowed ray ends, over the number of its cells above its surface.

## The situation check

### What the probes would gain

1. Few cells. All the block rays of a flat tile leave in about one direction. Across a tile of 16 pixels the view
   turns by less than 1°, so the mirror directions of the 64 blocks lie within one core of each other. Their core
   cones of 14.4° then fall into 1 to 4 cells. At roughness 0.25 and below, the GGX draws inside the core gather
   within about 7° of the mirror direction (α = 0.0625), so most of them fall into 1 or 2 cells. Only a curved
   surface or a normal map spreads them wider. So the borrowed rays reach about 1 to 4 of the 32 cells above the
   surface, 3% to 13%, on a surface where every pixel traces.
2. Few surfaces. A pixel traces a reflection ray only under roughness 0.5 (`ScreenTrace.MaxRoughness`). A matte
   surface lends no rays, so its probes gain nothing.
3. A small share of the noise. A probe's irradiance weighs each cell by the cosine to its normal. If the cells'
   errors are independent and alike, a cell holds cos² θ / Σ cos² of the irradiance's variance, and Σ cos² over the
   32 cells above the surface is about 32 / 3 ≈ 10.7. The mirror direction of a floor seen at a depression of δ
   lies at cos θ = sin δ from the normal. At δ = 30° that cell holds 0.25 / 10.7 = 2.3% of the variance, and at
   δ = 60° it holds 7%. So even a cell without any noise lowers the probe's standard deviation by only about 1% to
   3.5%. The gain is larger only where the mirror cell holds a bright, noisy source. Steering (#223) already gives
   up to 4 rays to the cells of the most light.
4. Part of a cell only. The borrowed rays sample the core around the mirror direction. A cell is a square of 25°, and
   at roughness 0.25 the draws cover a disk of about 7° radius in it, about a quarter of the cell. The balance
   heuristic lowers the variance only where the borrowed density is high, so the rest of the cell keeps its own
   ray's noise.
5. Shared noise of the cache. On the orbit ceiling, 63% of the light comes through the hash grid cache (#227, #242).
   A borrowed ray that ends on the same surface reads the same cache cells as the probe's own ray, so it does not
   average out the cache's own noise.
6. Last frame's rays. The probe pass runs before the tracer, because the tracer's leaving light reads this frame's
   probe light (`VulkanRenderer.RegisterPasses`). So a probe can take only the last frame's block rays. Their
   senders must be reprojected to this frame. The rays are new samples that the probes' history does not hold, so
   this lowers the gain only by the reprojection's losses.

So the probes would gain fewer noisy probes only on glossy surfaces, and there by at most a few percent of the
standard deviation. They would gain fewer rays only if the borrowed rays covered whole cells.

### What the borrowed rays cost

1. Reads. Each probe reads its tile's 64 block records, 24 bytes each, about 1.5 KB. At 2/3 scale on the deck
   there are about 3,600 probes, so about 5.4 MB per frame. The balance heuristic also needs each sender's lobe:
   its normal, roughness and view, read from the G-buffer at 64 pixels per probe.
2. Arithmetic. For each own ray in a reached cell, the balance heuristic sums the density of each of the 64 senders
   at that ray's direction (`reflectionDensity`). For each borrowed ray, it needs the probe's own density at the
   ray's direction (the plan's and the guide's, as in `screen_probe_trace.comp`).
3. Registers and shared memory. The cell sums of `screen_probe_trace.comp` read the rays of other invocations from
   shared memory. The borrowed rays need the same, about 2 KB more per probe. #298 measured that 768 bytes more of
   shared memory made the probe rays 0.22 ms slower on the deck, likely because fewer probes then fit on each
   compute unit.
4. A pass. None is needed: the reads fit into the probe rays' pass. A binding of the tracer's block images to the
   probe pass is needed.

### What skipped probe rays could save

A probe's 64 rays run as one workgroup of 64 invocations, one or two waves. A wave ends when its slowest ray ends. A
probe that skips the rays of 1 to 4 cells leaves its waves running, so it saves about nothing. Even at a saving in
proportion to the rays, 4 of 64 rays are 6% of the rays' 2.165 ms on the deck (#254), 0.14 ms. A skipped cell also
holds only the borrowed rays' core, so the rest of the cell loses its light unless the borrowed rays cover it whole.

### Expected verdict

A likely negative: a gain of a few percent of the grain on glossy surfaces only, no gain on matte ones such as a
ceiling, and a cost of reads, density sums and shared memory on every probe. The deck is at about 8.72 ms, over the
8.6 ms bar under a one-time exception, so any cost needs an equal saving, and the skipped rays give about none.

## How the measurements bound the answer

The experiment measures both sides with bounds, so that a full build of the balance heuristic is needed only if
the bounds leave the answer open.

| Measurement | Variant | What it bounds |
|---|---|---|
| Share of cells reached | the last frame's block records of each probe's tile, mapped to the probe's cells | the reach of the borrowing, exact |
| Grain, boil and level | each reached cell traces 8 more own rays of the probe's own density | the most that borrowing could lower the noise: more rays over the whole cell, of this frame, with an exact density |
| Cost of the borrowing | the reads of the 64 records and the senders' lobes, and the density sums, with the result kept | the least cost of a real borrowing |
| Saving of skipped rays | each reached cell skips its own ray | the most that skipped rays could save |
