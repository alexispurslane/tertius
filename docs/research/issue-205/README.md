# The turned lines: cost, tests and evidence (#205)

#205 splits each of the 32 far cones into k × k parts and carries one part of each cone per frame along the part's own line (ARCHITECTURE.md, "The turned lines"). This report records what the first build cost on aleph, where the cost came from, how the build came under the budget, and the evidence for the part count.

Terms:

| Term | Meaning |
|---|---|
| k | The parts per axis of a cone. P = k² parts per cone. |
| The read | `volume_far_border.comp`: each place on the outer grid's border marches 64 arcs of lines through the far store and sums each line's light into the part and cone of the line's direction. |
| The window | THE FAR WINDOW in `volume.glsl`: each cell's far lobes of its last P frames, and the mean that the cell shows. |
| A sweep | `volume_sweep.comp`: one workgroup per direction carries the light slice by slice through one grid. |
| The budget | #205 may add at most 0.06 ms to the exit cabin's frame against #208's head (8f70f2dd), and the deck's frame must stay under 7.6 ms. Both at 2/3 render scale on aleph's RX 9060 XT. |

## The first build cost 9 times the budget

Five interleaved runs against #208's head, at k = 3 (`tools/ab-timing`):

| Scene | #208's head | First build, k = 3 | Difference |
|---|---|---|---|
| Exit cabin | 8.417 ms | 8.966 ms | +0.549 ms |
| Deck | 7.219 ms | 7.910 ms | +0.691 ms |

Step timestamps, with three variant trees that each switch one new piece off, split the exit cabin's +0.55 ms:

| Step | Cost | Cause |
|---|---|---|
| Tap visibility and the read | +0.228 ms | The read's shared memory |
| Filters, both bounces | +0.218 ms | The window's reads |
| First bounce's sweeps, three grids | +0.091 ms | The parts' tap weights |

## The causes and the cuts

The read. The read runs beside the tap visibility and is bound by the latency of its texture reads, so its time depends on how many waves a SIMD holds at once. The first build kept each arc's runs of lines in shared memory, 15,872 bytes per workgroup, so a SIMD held 4 waves of it against 8 on #208's head (RADV's shader statistics). The read now adds each run straight into a sum per key (cone · 9 + part) with atomic adds of 64-bit fixed-point numbers: a high and a low word, and a low word that cannot carry. Integer adds give the same sum in any order, so the read stays deterministic. The read needs 4,608 bytes and holds 12 waves per SIMD. Each line's part also cost two normalizations and two cross products. A line's tangents along its cone's part axes are linear in the line's cosine and sine along the arc, so the arc now takes four dot products when it enters a cone, and two multiply-adds per line.

| Change to the read | Tap visibility and the read |
|---|---|
| #208's head | 0.248 ms |
| First build | 0.477 ms |
| Ordered rounds over the arcs' runs, same shared memory | 0.492 ms |
| Fixed-point sums, 4,608 bytes | 0.392 ms |
| Part axes once per workgroup | 0.341 ms |
| Tangents once per cone of an arc, and no carry | 0.314 ms |

The window. Each frame read all P slots of each lobe, and the slots of one cell lay together, so the invocations of a wave read memory 864 bytes apart. The slots now lie cell after cell, and each lobe keeps the window's sum in float: a frame adds its own slot and takes away the slot of the frame P before. The two filters went from +0.218 ms to +0.021 ms.

The sweeps. A sweep is a chain: each slice waits for the last slice's light, so its time is the latency of a slice's cells. Each of the 9 × 9 invocations swept four cells one after the other. With one invocation per cell of the 18 × 18 slice, every sweep takes 0.35 to 0.4 of its time, the near light's sweeps of the second bounce too. This change does not depend on the turned lines: it would make #208's head as fast.

| Sweep, exit cabin | #208's head | k = 3, 9 × 9 | k = 3, one invocation per cell |
|---|---|---|---|
| First bounce, 0.25 m grid | 0.068 ms | 0.100 ms | 0.033 ms |
| First bounce, 0.5 m grid | 0.076 ms | 0.107 ms | 0.037 ms |
| First bounce, 1 m grid | 0.079 ms | 0.106 ms | 0.041 ms |
| Second bounce, 0.5 m grid | 0.064 ms | 0.064 ms | 0.023 ms |

Two attempts did not help and are not in the build:

- To read the next slice's prep before the barrier made every sweep slower, the second bounce's too.
- To skip the near reads of the taps that only the parts use changed nothing measurable. The guard stays, because the read was of a value times 0.

The diagonal directions remain the slowest sweeps under the turned lines: a part's line uses all four taps and the prep of the twin direction, where the diagonal's own line uses one tap. Without the twin's read the first bounce's sweeps took about 0.008 ms less each.

## The final cost

Five interleaved runs of each scene against #208's head, `TERTIUS_FAR_LIGHT_PARTS` set to the part count:

| Scene | #208's head | k = 3 | Difference | #208's head | k = 2 | Difference |
|---|---|---|---|---|---|---|
| Exit cabin | 8.399 ms | 8.251 ms | −0.148 ms | 8.411 ms | 8.251 ms | −0.161 ms |
| Deck | 7.228 ms | 7.166 ms | −0.062 ms, within the runs' noise | 7.269 ms | 7.085 ms | −0.184 ms |

Every run of the exit cabin differs from every run of #208's head at both counts. The turned lines themselves still cost about 0.19 ms in the exit cabin (the 9 × 9 sweep at k = 3: +0.194 ms, k = 2: +0.186 ms). The sweep's one invocation per cell pays for them and more. The part count changes the cost little, because the window's sum and the read's sums do not grow with P.

## The pictures

All stills are settled (the still rule's warm-ups include P frames) at 2/3 render scale. The four-part pictures show #208's head at its own settled exposure (top left), the turned lines at #208's exposure (top right), the turned lines at their own settled exposure (bottom left), and the path trace at #208's exposure (bottom right).

Settled exposures, in stops:

| Scene | #208's head | k = 3 | k = 2 |
|---|---|---|---|
| The walk's frame 30 | 2.536 | 2.528 | 2.523 |
| Exit cabin | −0.166 | −0.269 | −0.258 |
| Orbit cabin | 4.029 | 4.032 | 4.038 |
| Deck | −3.138 | −3.179 | −3.173 |

The mean luma of each picture at #208's exposure is within 2 levels of #208's head in every scene, at both counts. The turned lines change the stills little.

### The exit cabin's near floor

The path trace lights the near floor softly from the window. Mean luma (0 to 255) of three floor patches at −0.166 stops:

| Patch | #208's head | k = 3 | k = 2 | Path trace |
|---|---|---|---|---|
| Left, under the wall | 8.2 | 6.5 | 6.7 | 11.9 |
| Middle | 28.1 | 17.9 | 18.6 | 23.5 |
| Right of the yellow line | 32.9 | 31.7 | 31.6 | 42.1 |

The turned lines do not bring the window's pool of light onto the near floor. They take light away from the middle patch, which #208's head showed brighter than the trace, and the left and right patches stay darker than the trace.

### The lamp housing's underside

Mean sRGB of the housing's underside in the walk's frame 30, at 2.680 stops:

| | R | G | B |
|---|---|---|---|
| #208's head | 187 | 166 | 153 |
| k = 3 | 194 | 174 | 162 |
| k = 2 | 194 | 174 | 164 |
| Path trace | 137 | 126 | 121 |

The CPU study predicted that k = 3 removes most of the excess over the trace. On the GPU the excess grows by about 8 levels.

## The walk

The walk films are at game speed, #208's head on the left and the turned lines on the right, at #208's settled exposure for frame 30 (2.536 stops).

Largest change of a cell's diffuse lobe from one frame to the next, in units of the brightest diffuse lobe of the frame before. A cell compares with the cell at its own place in the lattice, so the 1 m snaps count:

| | Largest | Median of the frames' largest | 90th percentile |
|---|---|---|---|
| #208's head | 0.518 | 0.075 | 0.238 |
| k = 3 | 0.507 | 0.073 | 0.237 |
| k = 2 | 0.507 | 0.075 | 0.238 |

A flicker test of the films: for each 16 × 16 tile, the change of a frame's luma from the mean of the frames before and after it. Over all tiles and frames, the turned lines add at most 2.2 levels at the 99th percentile and 6.0 levels at the 99.9th. The largest additions, up to 25 levels in frames 100 to 107, are at the top right corner. There a wall face that the turned lines light warmer and brighter comes into view behind a moving edge. The wall face holds its brightness from frame to frame, so this is no flicker.

At k = 2 the film has a pop. In frame 64, where the 0.5 m grid snaps, a post and the floor at the bottom right turn pink at once: one 16 × 16 tile reads 52.1 levels, against 29.3 on #208's head and 28.8 at k = 3, and 37.0 in the next frame. #208's head and k = 3 show the same pink two frames later and gradually. A second run of the k = 2 film gives the same frame bit for bit. The cells' diffuse lobes step by the same amount at this snap in all three trees (0.236 to 0.241 of the brightest lobe), so the pop does not come from the diffuse lobes that the step measure reads. k = 3 has no such pop.

## The closed halls

`ClosedHallResearch197` (#197's closed halls) at k = 3, k = 2 and #208's head. Levels of the hall's lit side and dark side at each hall's settled exposure:

| Hall | #208's head, lit / dark | k = 3 | k = 2 |
|---|---|---|---|
| 16 m, closed | 99.47 / 0.017 | 99.47 / 0.017 | 99.47 / 0.017 |
| 30 m, closed | 101.02 / 0.007 | 100.86 / 0.007 | 100.94 / 0.007 |
| 40 m, closed | 100.49 / 0.002 | 100.33 / 0.002 | 100.39 / 0.002 |
| 30 m, with a turn | 100.05 / 19.88 | 99.92 / 18.12 | 99.95 / 22.62 |
| 30 m, open | 36.51 / 36.48 | 35.41 / 35.39 | 35.46 / 35.43 |

No light leaks into a closed hall's dark side at either count.

## The shares at the cells

The up lobe of the floor row's cells on the 1 m grid, as in #208's report. "Far" is the far part of the filtered up lobe (the lobe less the near light's part) over the path tracer's light straight from outside. "Whole" is the whole up lobe over the tracer's light of all bounces.

| Cell | Far: #208's head | k = 3 | k = 2 | Whole: #208's head | k = 3 | k = 2 |
|---|---|---|---|---|---|---|
| Walk, 2.9 m | 0.07 | 0.08 | 0.16 | 0.19 | 0.20 | 0.26 |
| Walk, 3.9 m | 0.11 | 0.09 | 0.17 | 0.14 | 0.12 | 0.18 |
| Walk, 4.9 m | 0.19 | 0.12 | 0.21 | 0.23 | 0.18 | 0.24 |
| Walk, 5.9 m | 0.22 | 0.13 | 0.20 | 0.25 | 0.16 | 0.22 |
| Walk, 6.9 m | 0.25 | 0.14 | 0.19 | 0.26 | 0.15 | 0.20 |
| Exit cabin, 2.4 m | 0.20 | 0.20 | 0.23 | 0.21 | 0.21 | 0.23 |
| Exit cabin, 3.4 m | 0.21 | 0.19 | 0.20 | 0.22 | 0.20 | 0.21 |
| Exit cabin, 4.4 m | 0.42 | 0.34 | 0.33 | 0.43 | 0.36 | 0.35 |
| Exit cabin, 5.4 m | 0.69 | 0.49 | 0.46 | 0.71 | 0.54 | 0.52 |
| Exit cabin, 6.4 m | 2.06 | 1.12 | 1.11 | 1.75 | 1.08 | 1.06 |
| Exit cabin, 7.4 m | 1.54 | 0.87 | 0.84 | 1.36 | 0.86 | 0.83 |

The CPU study modeled the sweeps on the CPU and predicted a far share of 0.64 on the walk at k = 3, against 0.41 at k = 2. On the GPU the walk's first four cells hold 0.11 at k = 3 and 0.19 at k = 2, against 0.16 on #208's head. So on the GPU, k = 3 brings less of the walk's far light than #208's head. In the exit cabin both counts take away half of the excess beyond 6 m and bring the far cells to within 0.16 of the trace. They also take some light from the cells at 4.4 and 5.4 m, which were already below the trace. The orbit cabin's far light from outside is nearly 0 in the trace (0.0003), so its ratios there say nothing. Its whole lobe is 0.01 of the trace at every count, because Earth's light is missing (a separate issue).

`UnderALowRoofTheTurnedLinesBringTheEyeTheBandThatShowsBelowTheRoofsEdge` passes on the GPU: under its synthetic roof the band reaches the up lobe at 0.8 or more with k = 3. Why the walk does not show the same gain is still open.

## Mutants

Each mutant changes one line of a shader. Then `TurnedLinesTests` and the camera cut's test (`FarLightEaseTests.AfterACameraCutNoPlaceOnTheBorderShowsTheLightOfTheOldPlace`) run on the GPU.

| Mutant | Change | Killed by |
|---|---|---|
| estimate | The window leaves out the frame's own slot | The walk's steps, the settled cell, the switched-on light, at k = 2 and 3 |
| noring | The slots are addressed by the cell's place in the lattice, not in its grid's ring | The walk's steps at k = 2 |
| noreset | A camera cut does not empty the window | The camera cut, both floors |
| noleave | The sum does not take away the slot of the frame P before | The walk's steps at k = 2, the settled cell and the switched-on light at k = 2 and 3 |
| nocopysum | A cell that a move brings in does not add the copied slots to its sum | Survived at first. `ACellThatAMoveBringsInShowsAboutTheLobesOfTheCellBesideIt` now kills it at k = 2 and 3 |
| nolow | The read drops the low word of its fixed-point sums | The walk's steps at k = 2 and 3 |

The whole rendering suite passes on the final head, the closed halls, the furnace, the thin walls and the camera cut included.

## The part count by the orchestrator's rule

The rule: 3 × 3 if the exit cabin's extra time for #205 is at most 0.06 ms against #208's head and the walk film shows no flicker, otherwise 2 × 2. At 3 × 3 the exit cabin is 0.148 ms faster than #208's head, the deck is at 7.17 ms, and the walk film shows no flicker or pop. So the count is 3 × 3, the default (`RendererOptions.FarLightPartsPerAxis` = 3).
