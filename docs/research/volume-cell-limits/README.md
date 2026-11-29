# What one cell of the light volume can say: bugs #47, #48 and #49

Brought to `main` with #47 on 2026-11-29 from the parked branch `t3/light-volume-wall-sides` at 66cd68dd5, unchanged below this paragraph, so that `main` explains its own history. Two of its parts describe designs for #47 that were built and parked. Candidate D, with its note "After the choice", became the walls' design: a wall's two sides in two cells, joined by stored links. It is parked on `t3/light-volume-wall-sides` (pull request #55, closed unmerged). Candidate C became the opaque-walls trial, parked on `issue-47-opaque-walls` at 2619205e1. Its record is in `trial/`. Neither shipped. `main` ships a third design, the layer rule: its record is in `layer-trial/`, and `ARCHITECTURE.md` describes it. The sections "State of the decisions" and "6. My recommendation" give the plan of 2026-11-28, before the trials.

Written 2026-11-28 by the line orchestrator of the stack #22, #42, for the design of #47, #48 and #49. It holds facts and candidates. The last section holds my recommendation, apart from the rest. Nothing here is built, except the one-line switch of candidate A1, which was measured.

The code is the stack's head (#22 with the #42 prototype). Sizes are exact. Counts per frame come from the deck scene. Times per pass are not measured: section 1.4 says what is known.

## Summary

- The volume stores, for each cell and each of 32 directions, two numbers: the light that enters the cell and the light that leaves it. It stores one share of light that passes the cell. It gives a surface on screen six values per cell, one for each signed axis.
- All three faults come from one limit: a cell has no inside. It cannot say on which side of a wall its light is, and a surface cannot say which part of the cell's light can reach it.
- #49: a surface reads light that left the other face of its own wall. A change of one function removes it in the face's middle (measured).
- #48: a surface reads light from behind its own plane. The six values are a method made for light from far away.
- #47: light that enters a cell on one side of a wall is in the cell for surfaces on both sides.
- Two candidates repair more than one fault. Candidate A gives a cell face that holds surface the light for that surface: it repairs #49 and, for captured surfaces, #48. It needs no memory. Candidate D treats the existing pair "enters, leaves" as the two sides of a wall: it repairs #47 and #49. Neither is a known technique with a paper behind it. Both come from this code.

## State of the decisions

- 2026-11-28: the across-face read (A1) is the fix of #49, in both rounds of the filter. Its lead builds it.
- 2026-11-28: the user chose A2 for #48, "the surface's own normal". It starts as a prototype with two takes.
- 2026-11-28: the user chose two sides for #47: "okay, two sides, let's implement it". Opaque walls (candidate C) stay the fallback.
- 2026-11-28: the design of #47 keeps the user's choice and changes the store of candidate D. It is on the wiki page `light-volume-walls`. The note at the end of candidate D says why.

## 1. The model

### 1.1 Terms

- **Cell**: one cube of a grid. Three nested grids follow the camera: cells of 0.25 m, 0.5 m and 1 m. The two inner grids have 16³ = 4,096 cells each. The outer grid has 18³ = 5,832. Together 14,024 cells.
- **Cell face**: one of the six signed axis sides of a cell (+x, −x, +y, −y, +z, −z). 84,144 in all. A surface belongs to the cell face of its normal's largest component.
- **Bucket**: the record of one cell face: the summed area and oriented area of its surfaces, their summed paint and their summed outgoing light.
- **Direction**: one of 32 fixed transport directions, four per octant: one diagonal (1, 1, 1) and three tilted ones (3, 1, 1), (1, 3, 1), (1, 1, 3), with all signs.
- **Entering light** and **leaving light** of a cell in a direction: the light that travels in that direction when it comes into the cell, and when it goes out.
- **Clear share** of a cell in a direction: the part of the entering light that passes the cell.
- **Lobe**: one of six values per cell that a surface on screen reads. The lobe of a cell face is the entering light of all directions that travel against that face's axis, weighted by the cosine to the axis.
- **Receiver**: a surface on screen that reads the volume.
- **Lighting group**: a block of up to 4 × 4 × 4 cells that gets one evaluation of the lamps per side.

### 1.2 What is stored

One buffer of 15,258,176 bytes (14.55 MiB):

| Part | One entry per | Bytes per entry | Total | Holds |
|---|---|---|---|---|
| `surfaces` | cell face | 48 | 4,038,912 | area and oriented area, paint sums, outgoing light |
| `field` | cell and direction | 16 | 7,180,288 | entering and leaving light, RGB and transmission, as two half floats per channel |
| `bounce` | cell face | 16 | 1,346,304 | the light that reaches the cell face's surfaces, for the second bounce |
| `filtered` | cell and 12 lobes | 16 | 2,692,608 | six diffuse and six broad specular lobes |
| header | | | 64 | the grids' corners and one counter |

### 1.3 The passes

```mermaid
flowchart LR
  C[Capture<br/>raster] --> S[Shading<br/>raster]
  S --> T[Transfer to<br/>coarser grids]
  T --> O1[Source<br/>bounce 1]
  O1 --> W1[Sweep × 3 grids]
  W1 --> F1[Filter:<br/>light at surfaces]
  F1 --> O2[Source<br/>bounce 2]
  O2 --> W2[Sweep × 3 grids]
  W2 --> F2[Filter:<br/>the lobes]
  F2 --> R[Receiver<br/>per pixel]
```

| Pass | Shader | Reads | Writes | Work per frame |
|---|---|---|---|---|
| Capture | `volume_surface.frag` | every visible mesh, three times (one per axis), 72 × 72 pixels, no depth test | `surfaces`: area, oriented area, paint, glow | deck: 37,632 to 45,043 fragments, of which 20,186 to 23,642 write |
| Shading | `volume_shade.frag` | `surfaces` of a lighting group, the lamps and their shadows | `surfaces.source`: outgoing light of the first bounce | deck: 170 to 181 lighting points, 3.8 to 4.2 lamps each, at most 9. At most 2,064 points. |
| Transfer | `volume_restrict.comp` | the 8 child cells of each coarser cell | the coarser cell's `surfaces` | 9,928 cells × 6 sides, 2 dispatches |
| Source | `volume_source.comp` | the 6 buckets of the cell, and `bounce` in round 2 | `field`: the cell's own light and its clear share, per direction | 448,768 cell-directions, 1 dispatch per round |
| Sweep | `volume_sweep.comp` | 4 upwind cells per cell and direction, or the coarser grid at the edge | `field`: entering and leaving light | 448,768 cell-directions × 4 taps, 3 dispatches per round, one slice of cells after another |
| Filter, round 1 | `volume_filter.comp` | 16 directions per cell face with surface | `bounce` | at most 84,144 cell faces × 16 |
| Filter, round 2 | `volume_filter.comp` | 16 directions per cell face | `filtered` | 84,144 cell faces × 16 |
| Receiver | `volume_receive.glsl` | 8 cells × 3 diffuse lobes (and 3 specular) per grid that covers the pixel | the pixel's indirect light | 24 or 48 reads per pixel and grid |

Twelve compute dispatches and two raster passes per frame.

### 1.4 Time

The Linux job of #22 measured the volume as one pass: 0.992 ms on main and 1.183 ms with #22, of a GPU pass sum of 7.991 ms and 8.183 ms. No measurement splits the volume into its passes, and the Mac cannot judge frame time. So every time below is an estimate from the work counts, and is marked so. GPU timestamps around the fourteen steps in one Linux run give the split. That can ride on the matched job of #22 with #42.

### 1.5 Four properties that matter here

**P1. One clear share per cell and direction, from projected area.** `volume_source.comp`:

```glsl
        float area = dot(vec3(an.xyz), projected) / 4096.0;
        back += max(-area, 0);
        if (area <= 0)
            continue;
        front += area;
        ...
    float clear = 1.0 - min(1.0, max(front, back));
    vec4 transfer = vec4(source / max(1.0, front), clear);
```

where

- `an.xyz` = the summed oriented area of one bucket, in units of 1/4096 of a cell face.
- `projected` = the direction, scaled so that its largest component is 1. For (3, 1, 1) it is (1, 1/3, 1/3).
- `front` = the area of the cell's surfaces that face along the direction, as seen along it, in cell faces. These surfaces send light in this direction.
- `back` = the area of the surfaces that face against the direction. These surfaces stop light that travels in it.
- `clear` = the share of entering light that passes the cell.
- `source` = the light that the cell's own surfaces send in this direction.

A floor that fills a cell has `back` = 1 for a direction straight down, so `clear` = 0. For a direction that is tilted along the floor, such as (3, −1, 0), the floor's area as seen along it is 1/3, so `clear` = 0.67. That is right for the light as a whole: a ray at that slope falls a third of a cell while it crosses one cell. But the cell has one number for all the light in that direction. It cannot keep the rays that are already under the floor apart from the rays that are still above it.

**P2. Two values per cell and direction.** `volume_sweep.comp`:

```glsl
            vec4 outgoing = min(incoming * transfer.a + vec4(transfer.rgb, 0), vec4(65504));
```

where

- `incoming` = the entering light, the weighted mean of four upwind cells' leaving light.
- `transfer.a` = the clear share. `transfer.rgb` = the cell's own light in this direction.
- `outgoing` = the leaving light. The field stores both `incoming` and `outgoing`.

Where a wall fills the cell across a direction, these two values are the two sides of the wall: the entering light is the light in front of the wall, and the leaving light is what the wall's other face sends. No code uses this.

**P3. Taps inside the wall's own layer.** The sweep takes the entering light from four cells of the slice before, along the direction's largest axis. For a tilted direction (3, 1, 1) the weights are 4/9, 2/9, 2/9 and 1/9. Two of these cells, with 6/9 of the weight together, lie in the same layer as the cell across one of the two small components. Along a wall whose normal is that component's axis, those are the neighbor cells that hold the same wall. Their leaving light includes the light of the wall's far face.

**P4. Six lobes, weighted by the squared normal.** `volume_receive.glsl`:

```glsl
vec4 volumeLobes(int first, vec3 n)
{
    vec3 weights = n * n;
    return weights.x * volume.filtered[first + int(n.x < 0.0)] +
           weights.y * volume.filtered[first + 2 + int(n.y < 0.0)] +
           weights.z * volume.filtered[first + 4 + int(n.z < 0.0)];
}
```

where

- `n` = the receiver's unit normal.
- `volume.filtered[first + ...]` = the cell's lobe for one signed axis: the cosine-weighted entering light of the half sphere around that axis.
- `weights` = the squares of the normal's components. They add up to 1.

Each lobe is exact for a surface that faces its axis. A tilted surface takes three lobes, and each lobe holds light from up to 90° off its axis. So a tilted surface takes light from up to about 150° off its own normal. The receiver reads 8 cells around a point that lies 0.45 cells off the surface along its normal.

## 2. The three faults in this model

### #49: a surface reads its own wall's lit side (P3 at the last step)

A thin wall is lit on one face. Light leaves that face in directions that are tilted along the wall. The neighbor cells along the wall hold that light as leaving light. The sweep hands 6/9 of it to the next cell of the same wall as entering light. The wall's unlit face reads the entering light of every direction that travels against its normal, and the tilted ones do. Eight of its sixteen directions are tilted that way.

- Measured (#42 worktree, `wall-back-orange.png`): the unlit face of a 0.04 m wall shows (2.02, 0.81, 0) in scene-linear RGB, 12.5 times the real wash on the receiver wall. Today's rule gives the same value.
- No clear share is involved. The light does not pass the wall. It moves along it, and the cell cannot say on which side.
- The filter's first round already avoids this for the surfaces of the volume: `incidentAtSurface` takes the one cell that lies diagonally upwind, across each cell face that the direction crosses. Its comment names the fault. The second round, which makes the lobes, does not. The diagonal cell has an error of its own, which candidate A1 states.

### #48: a surface reads light from behind its own plane (P4)

The overhead panel of the cockpit faces down and a little sideways: normal (−0.39, −0.84, +0.38). It takes 15% of the −x lobe. A small glow patch lies on the −x side but above the panel's plane. The panel cannot see it. The lobe holds its light.

- Measured (#20 record, `cockpit-light-inventory.md`): the patches add 0.00090 of red at the panel where a bounce allows at most 0.000067, 13 times too much. By lobe: −y adds 0, −x adds 0.00062, +z adds 0.00028.
- A receiver that is cut at its own surface, computed from the 32 directions of the dump, removes 74% of the false rise. The rest is the coarseness of 32 directions.
- The method is the ambient cube of Valve's Source engine (Mitchell, McTaggart and Green, SIGGRAPH 2006 course, "Shading in Valve's Source Engine"). Its situation: six colors per static probe, to light moving models from bounce light that is far away compared with the model, on the hardware of 2004. Our situation differs in the one way that matters: our sources are a fraction of a metre from the receiver. So the fault is the method used outside the situation that it was made for.

### #47: a wall inside a cell passes light (P1 and P2)

The cockpit floor is a sheet inside one row of 1 m cells. Light under the floor enters those cells from below and from the side. Then two things go wrong:

1. **Surfaces above the floor read it.** A surface that stands on the floor, inside the same cell, reads the cell's entering light for rising directions. That light is under the floor. The cell has one entering light per direction for all its surfaces.
2. **It travels on.** For a rising direction that is tilted along the floor, `clear` is 0.67, so two thirds of the light under the floor leave the cell as if nothing stopped them, into the next cell of the row and into the row above. The cell at the hull's edge, where the floor does not fill the cell, lets 30% to 99% through.

- Measured (#20 record, `nose-glow-cases.jpg`): with the nose lamps' back sides emitting, the cabin floor rises by about 30 levels, and every straight path from the lamps to it crosses solid geometry. With the lamps captured 1 m forward, outside the hull, the rise falls to 8 levels.
- A sheet does block light that crosses it squarely: the floor cells have `clear` 0.00 for a ray straight up.
- The fault exists for every thin wall and every light, at the strength of the light. In an ordinary scene it shows as light at the foot of a thin wall, on surfaces within one cell of it, from the room on the other side. One cell is 0.25 m near the camera and 1 m beyond 4 m.

## 3. Candidates

Each candidate says what it stores, what it costs at our sizes, what it does not repair, where it comes from, and whether it keeps the one-line fix of #49. Costs in time are estimates unless a line says "measured".

### A. A cell face with surface gets the light for its own surface

The filter's first round already does this for the second bounce: it takes the diagonally upwind cell and weights the directions by the surface's own mean normal (`n = normalize(areaNormal)`). The candidate makes the second round do the same for a cell face that holds surface, and corrects which cells both rounds take. It has two parts, which can ship apart.

**A1. The across-face read (the fix of #49).** A cell face with surface takes no light from its own layer: of the sweep's four upwind cells, it takes only those that lie across the cell face's own axis, with the sweep's weights made to add up to 1.
- Stores nothing new. One function in `volume_filter.comp`, used by both rounds.
- Measured (#49 lead, a scene with a known answer, the same at all three cell sizes): the unlit face of a thin wall falls to zero in its middle. A band at the face's edges keeps about a fifth of today's value, because the receiver's 8-cell read takes neighbor cells without surface, which keep the old read. For a small emitter across open air, the receiver's mean is +9.5% against the exact value, the same as today. Near a large emitter it is −4.4%, where today gives −4.9%.
- The first form of this fix took the one cell that lies diagonally upwind, as the first round does today. It removes the wall fault as well, but it moves each beam of a small source 2/3 of a cell too far sideways: −10.4% in the small-emitter scene. So the first round's diagonal cell has that error today, and the fix replaces it there too.
- Does not repair #48 or #47. For a surface that stands on a thin floor, the cells across its own axis can still lie under the floor.
- Source: this code. Time: none expected, because it reads at most the same four cells.

**A2. The surface's own normal, and the receiver reads its own cell face.**
- The lobe of a cell face with surface is weighted by the mean normal of the surfaces in it, not by the axis. Then the lobe has no light from behind that surface. A receiver reads the lobe of the cell face that the capture puts it in (the largest component of its normal), in place of three lobes.
- Stores nothing new. The receiver reads 8 values in place of 24 for diffuse light.
- Expected effect on #48: for a flat surface it is the cut at the surface, which removed 74% of the false rise in the #20 lead's check. Not measured in this form.
- Does not repair: a receiver that the capture does not hold (glass, and anything not drawn into the volume) keeps the six lobes. Neighbor cells without surface keep them too, so an edge band like A1's is likely. A cell face that holds surfaces of different tilt has one mean normal for all.
- Open: the parent's condition "no step when a normal turns". A curved surface changes its cell face where its normal passes 45° between two axes. Each of the two lobes is right for its own mean normal, so the step is the difference of two estimates of nearly the same quantity. Its size is not measured. A blend over three lobes would bring the fault back for flat tilted surfaces, because the two other cell faces hold no surface there.
- Source: this code (the first round's rule). Time: less than today at the receiver.
- Keeps the fix of #49: yes. It extends the same lines.

### B. Six clear shares per cell, one per cell face

- Stores one clear share per cell face, beside the one per cell and direction: 336,576 bytes. The sweep reads the share of each cell face that a direction crosses. The #20 lead's estimate: 50 to 150 lines in `volume_source.comp`, `volume_sweep.comp` and `parentOutgoing`, and 10% to 20% of the sweep's time.
- Repairs: the cells at an edge, where a wall fills one side of the cell and leaves the other open.
- Does not repair: a wall through the middle of a cell (the cockpit's floor row), #48, #49.
- Source: anisotropic voxels, as in voxel cone tracing (Crassin, Neyret, Sainz, Green and Eisemann, Pacific Graphics 2011). Its situation: a sparse voxel octree, up to 512³ at the finest level as I recall it, on a GTX 480, 25 to 70 frames per second. A voxel there stores opacity per axis direction so that a thin wall does not turn half transparent when voxels are averaged into coarser levels. That is our transfer to coarser grids, so the technique fits. But their cells at the wall are far smaller than ours, and the paper names light leaking through thin geometry at coarse levels as a remaining fault. I have not re-read the paper for these numbers.
- Keeps the fix of #49: yes, independent.

### C. A wall that spans the cell stops every direction that crosses it

- For a cell with a wall across it, `clear` becomes 0 for every direction that crosses the wall's plane, also the tilted ones, where it is 0.67 today.
- Stores nothing. A few lines in `volume_source.comp`.
- Repairs: the travel of light through a wall's cell row (the second half of #47), including into the finer grids.
- Does not repair: surfaces in the wall's cell still read the entering light of the wrong side (the first half of #47). #48, #49.
- Cost in light, by rough arithmetic: a face sends about a quarter of its bounce light in the eight directions that are tilted along itself. Today about 60% of that light leaves the wall's layer, because each next cell of the same wall stops a third of it. With this candidate each next cell stops all of it, and about 33% leaves. So a wall loses roughly an eighth of its bounce light near itself. That is dimmer washes along floors and walls. The user accepts lost light in general, but this loss is in the wash that #42 is about.
- Source: this code. It is the usual "thicken the blocker" step of grid methods: Light Propagation Volumes (Kaplanyan and Dachsbacher, I3D 2010) add a coarse blocker grid for the same reason. Their situation: grids of 32³ cells as I recall, two-band spherical harmonics per cell, light injected from reflective shadow maps, consoles of 2009. Their paper accepts light through geometry thinner than a cell. I have not re-read it for these numbers.
- Keeps the fix of #49: yes, independent.

### D. The pair "enters, leaves" as the two sides of a wall

In a cell with a wall across a direction, the entering light is in front of the wall, and the light that the wall's far face sends is behind it. The field already stores both (P2). The candidate makes the sweep and the surfaces treat them as two states.

- **In the sweep:** a tap from a neighbor cell in the wall's own layer carries two kinds of light today as one number: light that passed the neighbor (still in front of the wall) and light that the neighbor's far face sent (behind the wall). The sweep hands them on apart: the first to this cell's entering light, the second straight to this cell's leaving light. Where this cell has no wall, both join again. It needs the share of the cell that the wall spans, from the bucket's area along its own normal.
- **At a surface:** a cell face with surface takes, per direction, the light of its own side of the cell's wall. In front of the wall, that is the across-face read (A1). Behind the wall, it is what the wall's face sent plus what came through real holes: the leaving light minus the passed part, which the filter can form from the stored pair and the cell's six buckets.
- **Stores:** to know its side, a cell face needs the mean position of its surfaces: 16 bytes per cell face, 1.35 MB (9% of the buffer). The sweep's working memory per work group doubles, from 10,368 to 20,736 bytes. Vulkan guarantees only 16,384, so this needs half floats or a device check. The `field` does not grow.
- **Time (estimate):** the sweep gains a few operations per tap. The filter gains a side test and six bucket reads for cell faces with surface in cells that have a wall. I expect under 10% of the volume's time, and this is the least certain number in the document.
- **Repairs:** both halves of #47 for a wall that spans its cell, at every cell size. #49, as the case "in front of the wall".
- **Also gains light:** today the next cells of a wall stop about 40% of the light that the wall sends along itself (the arithmetic of candidate C), although that light already left the wall. With two states that light is behind the wall's face and nothing stops it.
- **Does not repair:** #48. A cell with two walls at different angles. A wall that ends inside the cell is only as good as its spanning share. A receiver that the capture does not hold.
- **Unknown:** energy near the end of a wall, slanted walls, and whether the side test is stable when the camera moves the grid by one cell. It needs a prototype with the closed-box test of #47 and the thin-wall test of #49.
- **Source:** this code. I know no paper that does it this way. Its relatives are the directional blockers of B and C.
- **Keeps the fix of #49:** yes, as one of its two branches.

**After the choice: where D's second side is stored.** The design work found, by arithmetic, cells that two lights cannot hold. A cell where two walls meet (every edge of a closed box) has one wall for its two lights, and the second wall covers only a part of the cell's cross-section, so about half of the light on one side of it passes. A cell where a floor meets a hull holds three spaces. A slanted wall crosses the taps of its own layer. So the design keeps one light per cell, the light at a fixed reference point of the cell, and a surface between the reference points of two cells stops the sweep's tap between them and shows its own lit face. A wall then has its two sides in two cells. That needs the mean position of each cell face's surfaces (the same 1.35 MB) and no growth of the sweep's working memory. Its limits are on the wiki page.

### E. Other bases for the receiver (for #48)

**E1. The receiver cuts the 32 directions at its own surface.** Stores nothing. 256 reads per pixel and grid in place of 24 (measured count), so about ten times the receiver's cost. Measured effect: 74% of the false rise removed. It reads the entering light directly, so it loses the fix of #49 unless it gets the same rule. Source: this code.

**E2. Nine spherical-harmonic coefficients per cell in place of six diffuse lobes.** Stores 9 values in place of 6: +673 KB. The receiver reads 72 values in place of 24. By the formula, the nine-coefficient form of a cosine lobe gives about −0.01 for a source 107° off the normal, where it should give 0, so it removes nearly all of #48 for one source, and it is smooth when a normal turns. It can give small negative light near a strong close source. Source: Ramamoorthi and Hanrahan, SIGGRAPH 2001, "An Efficient Representation for Irradiance Environment Maps". Its situation: light from an environment far away, where nine coefficients give the irradiance within about 1% on average as I recall. Our close sources are outside that situation, so the error bound does not carry over. Keeps the fix of #49: yes.

**E3. Twelve narrower lobes** ("ambient dice", Iwanicki and Sloan, 2017, made for baked probes in a shipped game, as I recall). Stores 12 in place of 6: +1.35 MB. Narrows the fault and does not remove it. Keeps the fix of #49: yes.

**E4. Six narrower lobes.** Stores nothing. Each lobe takes light from less than 90° off its axis. A tilted surface then loses real light, and a surface on an axis is no longer exact. Keeps the fix of #49: yes.

### What does not carry over

- **Visibility per probe** (DDGI: Majercik, Guertin, Nowrouzezahrai and McGuire, JCGT 2019). Each probe stores the mean distance and its square to the nearest surface per direction, from traced rays, and a receiver gives less weight to a probe that it cannot see. Its situation: hardware ray tracing, probes about a metre apart, and a paper whose subject is these leaks. Our capture is a raster of area, not rays, so a cell has no distances per direction. Getting them is a new capture, not a change of the read.
- **Finer cells at walls** (the octree of voxel cone tracing). Our thin walls are 0.04 m and sheets with no thickness. No cell size that we can afford is below that.

## 4. Which candidates repair more than one fault

| Candidate | #47 travel | #47 surfaces in the wall's cell | #48 | #49 | New memory | Keeps the #49 fix |
|---|---|---|---|---|---|---|
| A1 across-face read | no | no | no | yes, measured | 0 | is the fix |
| A2 own normal, own cell face | no | no | yes for captured surfaces, 74% expected | no | 0 | yes |
| B six clear shares | edge cells only | no | no | no | 340 KB | yes |
| C spanning wall stops all | yes | no | no | no | 0 | yes |
| D two sides of a wall | yes | yes | no | yes | 1.35 MB | yes, as one branch |
| E1 cut from 32 directions | no | no | yes, 74% measured | no | 0 | no, unless repeated |
| E2 nine coefficients | no | no | yes, by formula | no | 673 KB | yes |

- A1 with A2 is one idea: the second round of the filter does for a cell face with surface what the first round does. It covers #49 and #48.
- D covers #47 and #49.
- A2 with D covers all three, and the two share one statement: a cell face with surface gets the light for its own surface, by its own normal and its own side of the wall.
- No candidate repairs a receiver that the capture does not hold.

## 5. What is not known

1. How much the across-face read changes the second bounce. The #49 lead measures it before the fix. (Settled since the first version: the across-face read is as close to the known answer as the better of the old read and the diagonal cell, in every measured scene.)
2. The time of each pass.
3. The size of A2's step where a curved surface changes its cell face.
4. Everything about D beyond the argument: it has no prototype.
5. How much of #47 a film at normal exposure shows after the shuttle's asset fix. The one large case came from glow inside the hull, which that fix removes.

## 6. My recommendation (apart from the candidates)

1. A1 now, as the #49 pull request. The known-answer test favors the across-face read.
2. A2 next, as a prototype behind a switch with two takes: the panel case of #48, and a curved surface that turns through 45° for the step. It costs no memory and makes the receiver cheaper, so it is the cheapest way to know whether #48 needs a new basis at all.
3. For #47, a prototype of D against the closed-box test before any choice between D and C. C is small and certain but takes light from the washes. D keeps the light and has open questions.
4. B and E only if those fail.
5. Split the volume's time by pass on the matched Linux job, before any of these is judged for cost.
