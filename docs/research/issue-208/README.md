# Where the light volume loses its light (#208)

The light volume carries light correctly inside its box. It loses light at the box's border, because the border gives every cell the far light that the eye sees. In the orbit cabin, a second cause is larger: the volume carries the light of two surfaces at most.

This folder holds the diagnosis. It changes no engine code.

## Terms

| Term | Meaning |
|---|---|
| Box | The outer grid of the light volume: 18 cells of 1 m on each axis around the camera. |
| Far light | Light whose last surface before the receiver lies outside the box. |
| Far store | A cube map at the eye, 128 texels a side, with the light of the surfaces outside the box. It is black where the eye's first surface lies inside the box (THE FAR MASK in `face_light.glsl`). |
| Border light of a direction | The far store's light, summed over the cone of one of the volume's 32 directions (`volume_border.comp`). |
| T_d | The share of a cell's line along direction d that reaches the box's border, from 0 to 1. |
| Up lobe | A cell's light on a surface that faces up, as E / π in luma. |
| Number of surfaces | How many surfaces a path meets between the light source and the receiver. The volume carries one and two. |

All engine values come from one frame per scene on c2fd558e8, at frame 23 of a still script. All traced values come from `tools/pt.cpp`, which reads the same frame's triangles, paints and lamps. The rows are the four cells of the 1 m grid above the floor in front of the camera, about 0.4 m over the floor, from 2.4 to 5.9 m.

## The reference of the orbit cabin was wrong

The earlier reference for the orbit cabin's floor at 6 m was 0.0085 for light of at most two surfaces. The right value is 0.0054. The sun stands straight above that cabin.

In the tracer, the sun grazed the outer window sills and lit a strip a few millimeters wide, which the engine's shadow map cannot resolve. Two sampled pixels on those sills also made the whole difference in direct light (546 against 275). Without them the sums are 274.4 (tracer) and 274.7 (engine). Every orbit cabin value here uses the lamps alone (`NOSUN=1`).

## The causes

Mean up lobe of the four cells. "Share" is the part of the scene's lost light.

| Part of the light | Orbit cabin: engine / traced | Share | Walk, frame 30: engine / traced | Share | Exit cabin: engine / traced | Share |
|---|---|---|---|---|---|---|
| Starts and stays inside the box | 0.00244 / 0.00268 | 3% | 0.0208 / 0.0265 | 1% | 0.0087 / 0.0079 | 0% |
| From outside, then one surface inside | 0.00014 / 0.00112 | 11% | 0.0018 / 0.0332 | 8% | 0.0135 / 0.0092 | -1% |
| Straight from outside | 0.00126 / 0.00168 | 5% | 0.0047 / 0.3589 | 87% | 0.2617 / 0.9049 | 99% |
| Three and more surfaces | 0 / 0.00712 | 81% | 0 / 0.0147 | 4% | 0 / 0.0124 | 2% |
| All | 0.0038 / 0.0126 | | 0.027 / 0.433 | | 0.284 / 0.934 | |
| Engine ÷ traced | 0.31 (0.70 of two surfaces) | | 0.06 | | 0.30 | |

The exit cabin's mean hides an error of both signs. At 2.4 m the cells get 0.20 of the light straight from outside, and at 7.4 m they get 6.8 times it.

The part that starts and stays inside was measured with the border light set to 0. Single cells lie between 0.80 and 1.23 of the traced value, but for one cell of the walk at 0.53.

## Stage by stage

| Stage | Engine ÷ traced | Verdict |
|---|---|---|
| Direct light on the planes, orbit cabin | 1.00 | Right |
| Direct light on the planes, walk and exit cabin | 1.21 and 1.38 | Adds light. The exit cabin's amount is tiny (0.003 against 0.002) |
| Taps and sweeps (`tapPass`, `keep`), light that stays inside the box | 0.91 orbit cabin, 0.79 walk, 1.10 exit cabin | Not the cause |
| Far store, mean of each lit face | 0.97, 1.10 and 1.46 in the walk, 1.01 to 1.38 in the exit cabin | Loses no light that it is meant to hold |
| Border light with T_d, straight from outside | 0.75, 0.01 and 0.29 | The cause |
| The pixel's read ÷ the lobes, 3 to 5 m | 0.99 to 1.03 orbit cabin, 0.79 to 1.27 walk, 0.76 to 1.16 exit cabin | Not the cause |

The engine's store also holds the light of the eye's surroundings, and the tracer's store values do not. So the store's ratio can lie above 1.

## Why the border loses the light

The far light of one surface, with each step that loses some of it. Each row reads the true surfaces with the engine's own T_d. Means of the same cells.

| Read | Walk | Exit cabin |
|---|---|---|
| Traced | 0.350 | 0.888 |
| From the cell's place, every surface, with the engine's T_d | 0.135 | 0.913 |
| From the cell's place, from a store that leaves out the surfaces inside the box | 0.102 | 0.898 |
| From the cell's place, from today's far store | 0.019 | 0.171 |
| Today: the eye's border light for every cell | 0.005 | 0.262 |

Three things go wrong:

1. **The mask counts occlusion twice.** The store is black where something near hides a far surface from the eye. T_d then takes away what is hidden from the cell. A surface must pass both tests, but only the second one is right. Of the far light that reaches the walk's cells, the eye sees 10 to 17% of its surfaces. A store without the surfaces inside the box sees 64 to 78%.
2. **The light is read at the eye's place.** The exit cabin's cells at 6 to 7 m get the light that the eye sees through the glass. From their own place, a dark wall just outside the box stands there.
3. **One line per direction** ([#205](https://github.com/alexispurslane/tertius/issues/205)). In the walk, the light enters through narrow windows. At 2.9 m every line that could carry it is closed, and T_d is 0.

The order matters. The third fault costs the most in the walk, but repairing it alone brings almost nothing, because today's border light for those directions is nearly 0.

The orbit cabin shows the same root on its ceiling. The lit floor outside the box gives the ceiling's cells 0.0002 today. By place from a store without near surfaces it gives 0.0016 to 0.0024, and the traced value is 0.0017 to 0.0031. This is the light of the row "from outside, then one surface inside".

## The proposed fix

The border gives each cell the far light of the cell's own place. It needs two parts together:

1. The far store leaves out the surfaces inside the box, as #190 built it. #190 measured that second drawing at 0.051 ms on the deck and 0.026 ms in the crowd.
2. Each cell of the outer grid reads that store from its own place along each direction, with the store's distances. The sum over the 32 directions with T_d stays, and so do the sweeps and the planes.

#191 replaced #190's store with the mask because the store flooded the orbit cabin with Earth's light from below its floor. That happened because each direction had one value for every cell. A cell that reads from its own place meets the floor outside the box first. `TheFloorOfAClosedHallTakesNoLightFromABrightGroundBelowIt` must prove this.

What the prediction says, at the cells and before any build:

- Exit cabin: the light straight from outside goes from 0.29 to about 1.0 of the traced value, as a mean of the row. Single cells still differ: 1.4 times at 4.4 m, 0.4 at 5.4 m and 3.8 times at 7.4 m, because of T_d.
- Walk: all the light goes from 0.06 to about 0.3 of the traced value. **The bar of one half needs #205 too.**
- Orbit cabin: the light of two surfaces goes from 0.70 to at most about 0.9.

The prediction uses exact surfaces in place of the store's 128 texels, and it has no error of a search through the store. The cost of the read per cell is not measured.

## More bounces

More bounces are the orbit cabin's largest cause and a small one elsewhere. A third pass of the sweeps raised the orbit cabin's cells from 0.00384 to 0.00426, the walk's from 0.0273 to 0.0305 and the exit cabin's from 0.284 to 0.289 (`tools/passes.patch`). In a plain white room the missing bounces make the picture evenly darker, and the exposure adapts to that.

## Limits of this diagnosis

- It covers one row of cells and one frame per scene. The deck was not traced.
- In the orbit cabin, every ray of the tracer from the eye hits something inside the box, although the engine's map sees past the box. The cause is not known. So the read from today's far store and the far store's check have no meaning for that scene.
- The prediction covers the light of one surface. The light of the eye's surroundings in the store is not part of it.

## Pictures

Left: the base. Right: the same frame with its indirect diffuse light replaced by the path-traced light of all bounces. Both sides use one exposure, the settled one of the scene before the border-line fix. The grain on the right is the tracer's noise.

| Scene | Exposure in stops | What to look at |
|---|---|---|
| ![The orbit cabin](pictures/orbit-cabin.png) | 4.10 | The base's walls and ceiling are darker and fall off with distance |
| ![The walk at frame 30](pictures/walk-frame-30.png) | 4.04 | The floor near the camera and the walls |
| ![The exit cabin](pictures/exit-cabin.png) | 0.00 | The far wall and floor of the base are far too bright, from the map at the eye (#197) |

## The tools

Set `S` to a work folder. The scripts read `$S/pt8/dump/<scene>`, where the scene is `orbitcabin`, `w30` (the walk's frame 30) or `cabin` (the exit cabin), and they expect the tracer's binary as `$S/pt8/pt`.

1. Apply `tools/dump.patch` to a tree and build the demo in Release.
2. Run the scene's still script with `TERTIUS_DUMP_VOLUME=<folder> TERTIUS_DUMP_RAW_FRAMES=23 TERTIUS_DUMP_SCENE=1` and `--exposure 0 --in-flight 1`.
3. Build the tracer in the dev shell: `g++ -O3 -ffast-math -fno-finite-math-only -std=c++20 -pthread -o pt pt.cpp`.

| Script | Result |
|---|---|
| `lobes_by_surfaces.py`, `lobes_by_place.py` | The up lobes by number of surfaces, and by where the light comes from. The second one also reads a dump with the border light set to 0 from `$S/pt8/nob` |
| `causes.py` | The table of causes, from the results of the others |
| `planes.py`, `far_store.py`, `pixel_read.py`, `passes.py` | One stage each |
| `read_by_place.py`, `ceiling_by_place.py`, `seen_from_the_eye.py` | The prediction of the fix |
| `pictures.py` | The pictures |

`results/` holds the output of each script.
