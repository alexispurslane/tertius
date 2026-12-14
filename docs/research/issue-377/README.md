# Issue 377: the noise of young probe histories

After a turn of the eye, the part of the view that the turn reveals fills in blotches for about 1 s, and a faint line
can stay at its edge. This record holds the measurements of the cause, the two designs that were weighed, and the
evidence for the one that was built.

Terms, each with one meaning in this record:

- A **history** is the running mean that the screen probes' temporal filter keeps for each pixel
  (`screen_probe_temporal.comp`). Its **age** is the number of frames since it started, at most 48.
- A **young** history is younger than 48 frames. An **old** history is 48 frames old.
- The **light of the frame** is the diffuse light that the probes give a pixel in one frame, before any history.
- The **gather** is the step that makes a probe's diffuse light from rays: the probe's own 64 rays and those of the
  probes of the tiles around it (`screen_probe_harmonics.comp`). Its **reach** is the number of tiles that it goes out
  on each side. Main's reach is 2, so a probe gathers 5 × 5 probes.
- The **cache** is the hash grid of world-space cells that holds the light of the bounces (`probe_cache.glsl`). A probe
  ray that hits a surface reads the cell there.

## The films and the measures

The films are those of #327 (`docs/research/issue-327/README.md`): the orbit cabin's turn of 104.7° at frame 1140
(`turn-1140.json`), and the control, the same film with the eye in the turned view from frame 0
(`control-1140.json`). Each runs at 1280 × 720, headless, at 60 frames per second and an exposure of −3.64 stops, at
the noise seeds 0, 37, 101, 211 and 503.

Every measure is in display levels, 0 to 255, over the rows y 380 to 600, and gives the turn's film less the control's
at the same seed, as a mean over a window of frames after the turn. The reveal line is at x 1010 to 1012.

| Measure | What it reads |
|---|---|
| Revealed part | the mean level of x 1030 to 1280 |
| Kept part | the mean level of x 760 to 1000, whose histories are old |
| Edge step | the mean of the 9 columns x 1013 to 1021 less that of x 1000 to 1008 |
| Seam step | the mean of x 1025 to 1065 less that of x 965 to 1005 |
| Blotch | the spread (standard deviation) over the 8 × 8 pixel blocks of x 1032 to 1280, y 376 to 600, after the mean of that part is taken out |

A **pair of controls** is the same measure between the controls of two seeds. Ten pairs exist. A value "inside the
largest pair" is smaller in size than the largest of the ten in the same window.

Two views of each film exist. The picture is what the renderer shows. The research switch
`TERTIUS_PROBE_FRESH_VIEW=1` shows the light of the frame in place of the history, so one film gives the noise before
the temporal filter.

## Main today

Main at 21891928a, which holds the lag match of #373 (`results/bar-main.txt`). A star marks a value outside the
largest pair of controls of its window.

| Frames after the turn | 5-9 | 10-14 | 15-29 | 30-59 |
|---|---|---|---|---|
| Revealed part, seed 0 | +0.98 | +1.58 | +1.98 | +2.05 |
| Revealed part, seed 37 | −2.36* | −2.36* | −1.95 | −1.02 |
| Revealed part, seed 101 | +0.01 | +0.68 | +1.35 | +1.08 |
| Revealed part, seed 211 | −1.20 | −1.58 | −1.66 | −0.95 |
| Revealed part, seed 503 | −0.80 | −0.62 | −0.95 | −1.44 |
| Revealed part, rms over the seeds | 1.31 | 1.51 | 1.62 | 1.37 |
| Revealed part, pairs of controls, rms | 1.44 | 1.39 | 1.49 | 1.61 |
| Revealed part, largest pair | 2.25 | 2.34 | 2.72 | 2.59 |
| Kept part, seed 503 | −2.19* | −2.37* | −2.80* | −2.92* |
| Kept part, largest pair | 1.10 | 1.54 | 1.90 | 2.03 |
| Edge step, rms over the seeds | 0.58 | 0.52 | 0.44 | 0.35 |
| Edge step, largest pair | 0.37 | 0.33 | 0.35 | 0.34 |
| Blotch, seed 0 | 3.06* | 2.97* | 2.41* | 2.01 |
| Blotch, seed 37 | 2.41* | 1.94* | 1.67* | 1.20 |
| Blotch, seed 101 | 1.90 | 1.59 | 1.18 | 0.96 |
| Blotch, seed 211 | 2.61* | 2.03* | 1.45* | 1.37 |
| Blotch, seed 503 | 1.79 | 1.35 | 1.05 | 0.78 |
| Blotch, largest pair | 2.09 | 1.94 | 1.39 | 2.10 |

The seeds that stand out differ from those in the issue's table, which was taken at 67e8543ee: there seed 0 read
+2.7 in the revealed part, and here seed 37 reads −2.4. The merges of main since then changed three shaders that the
probes include, and a changed build draws its noise anew (see "Two builds").

## The cause has two parts

The films of the light of the frame split the noise in two (`results/parts-cache-and-guide.txt`,
`results/frames-fresh-light.txt`, `results/bar-fresh-light.txt`).

1. **A fast part.** The mean of a band changes from frame to frame by a spread of 1.6 to 2.0 levels for 9 columns,
   and 1.2 to 1.5 levels for the whole revealed part. A history of `n` frames holds this part divided by the root of
   `n`. This is the part that a young history shows and an old one does not.
2. **A slow part, which belongs to the cache.** The mean of the revealed part in the control wanders by a spread of
   3.3 levels over 180 frames, and it agrees with itself to +0.79 one frame later, +0.64 after 8 frames and +0.43 after
   32 frames. With the cache off (`TERTIUS_PROBE_CACHE=0`) the light falls from 118 levels to 15.5, so 87 % of it arrives
   through the cache, and the agreement after 1 frame is +0.14: the rays alone are white in time. A history of 48 frames
   cannot average a noise that holds for 32 frames.

The turn disturbs the slow part over the whole screen, old histories included. In the light of the frame, the turn's
film stands off the control by 1.4 to 2.7 levels rms over the revealed part and by 1.2 to 2.0 over the kept part,
through frame 59, and the two come together by frame 120. With the cache off they stay within about 1 level at once.

So the revealed part's mean, the first line of the issue's bar, follows the cache's slow noise and not the age of the
histories:

- Its rms over the seeds, 1.3 to 1.6 levels, equals the rms of the pairs of controls, 1.4 to 1.6.
- The kept part at seed 503 stands 2.2 to 2.9 levels off through frame 59, outside its largest pair in every window,
  although all its histories are old.
- With 5 seeds and 4 windows, 20 draws stand against the largest of 10 pairs of the same spread, so about 1 draw in
  11 falls outside by chance. Main shows 2 of 20.

A change that acts on young histories can not move this measure. The blotch and the edge step are the measures that
the young histories decide: both read differences inside the turned view, which the screen-wide state leaves alone.

## Two builds

Two builds of the same code with different research switches compiled in, both with every switch off, gave frames
that are equal up to frame 320 and differ from frame 321 on. One build filmed twice gave 1380 equal frames. So each
build repeats itself, and the two differ by the rounding of their compiled shaders.

The difference shows which part is which. Between the two builds, the frame-to-frame changes of a band of 9 columns
agree to only +0.33, so the fast part is a new draw. The slow part is the same: the picture of each seed follows the
running mean of the light of the frame of its own seed from the other build to +0.88 to +0.97, and that of another
seed to between −0.86 and +0.83 (`results/one-run-seen-twice.txt`). The slow part comes from the seed, through the
directions of the cache cells' own rays, and a rounding difference does not move it.

## What did not lower the fast part

Research switches on the rays, each as the light of the frame at seeds 0 and 503
(`results/parts-ray-variants.txt`). The fast part is for 9 columns, in the control.

| Variant | Fast part | Blotch of one frame |
|---|---|---|
| Main | 1.69 to 1.85 | 4.4 to 5.9 |
| Guide and steering off | 2.71 to 2.80 | not comparable (a different light) |
| The probes of 5 × 5 tiles take the 25 places of a grid inside their cells | 1.59 to 1.60 | 3.7 to 6.1 |
| A cache cell younger than 8 samples updates every frame with 4 rays | 1.69 to 1.76 | 4.2 to 5.6 |
| Every cache cell traces 4 rays an update | 1.51 to 1.64 | 4.0 to 5.2 |
| The gather's reach 4 in place of 2 | 1.10 to 1.13 | 2.9 to 4.1 |

Only a wider gather lowers it, and by what the count of probes predicts: a tent of reach 4 holds the weight of 54
probes against 18 at reach 2, and the root of 18 / 54 is 0.58.

## What failed before the two designs

Five early trials failed on measured evidence and shaped the two final designs:

1. A fine-scale local lag field (`results/design-1-model.txt`, `scripts/simA.py`): the light of one frame agrees to only +0.78 across the reveal line during frames 1 to 14, so an offline model cut the edge step rms from 0.58 to 0.57 in frames 5 to 9 and from 0.52 to 0.48 in frames 10 to 14. It leaves interior blotches untouched.
2. A plain wide tent gather for young probes (`h-r8`): one-sided truncation at the wall-floor crease pulled brighter foreground floor probes (+3.69 levels below the crease), and truncation at the bottom and right screen edges darkened those edges (−2.77 and −1.70 levels). That bias raised the edge step to +1.68 rms across all five seeds.
3. World-distance symmetric pairing: weighting paired probes by world distance introduced +1.59 levels of Jensen brightening on the perspective floor because floor radiance varies linearly in screen y and nonlinearly in world distance. Pairing also dropped horizontal neighbors near the right viewport border and left right-edge jitter unsmoothed.
4. Degree-2 Savitzky-Golay (local quadratic) in screen coordinates (`f1`, `f2`, `results/doorway-steps.txt`): degree-2 passed all 11 of 11 five-seed `ProbeHistoryLagRenderTests` with near-zero bias, because a quadratic fit eliminates second-order curvature error. It cut orbit cabin blotches by only 4 % to 8 % (`f1`) and 2 % to 3 % (`f2`), because `screen_probe_harmonics.comp` already correlates adjacent probes over 3 to 4 tiles and a degree-2 passband passes 4-tile waves nearly unattenuated.
5. Plain degree-1 local linear regression without irradiance edge-stopping (`g1`, `g2`): degree-1 eliminates slope bias on creases, borders, and 1/z floors and cuts 4-tile blotches by 15 % to 28 %, even with angular reach scaled by viewport height. On compact 640 × 360 doorway scenes (`ProbeHistoryLagRenderTests`), second-order irradiance curvature still shifted `GlowAndSteadyPanel` by +0.0383 (`g1`) and +0.0165 (`g2`), `Glow` by −0.0431 (`g1`), and `MetalFloor` by +0.0323 (`g1`) and +0.0208 (`g2`).

## Paper situation check

Both final designs borrow one mechanism from SVGF's edge-stopping A-Trous filter (Schied et al. 2017): a luminance range weight beside the geometric plane weight.

- Source situation: SVGF denoises 1-sample-per-pixel path-traced direct and indirect radiance at 1080p with 3 to 5 full-screen A-Trous passes driven by a per-pixel temporal variance estimate.
- Tertius situation: Tertius traces 64 rays per 16 × 16 probe tile (`3,600` probes at 720p) and gathers 5 × 5 probes before per-pixel integration and a 48-frame temporal filter. Only young histories (`age < 48`) need extra spatial pooling, and the deck walk allows at most +0.02 ms of added GPU time.
- Why the mechanism applies: full-screen multi-pass A-Trous with variance estimation exceeds the +0.02 ms budget and adds no value on settled pixels. A single symmetric relative luminance weight `delta = (Lk - L0) / (Lk + L0)` inside local linear regression costs one division and one exponential per tap, stays exposure-invariant across any brightness scale, and stops smoothing across steep spatial light curvature (doorways, lamps, panels, specular lobes) while pooling 5 % to 15 % linear blotches on flat walls and floors at nearly full weight.

## The two designs

Both designs act on young histories (`age < 48`) only, keep each pixel's own spatial position (no seed copied from across the reveal line), use the same plane weight (`PlaneWidth = 0.02`), use the same symmetric relative luminance weight (`LumaSigma = 0.08`, about 16 % linear radiance), and use degree-1 local linear regression in screen coordinates.

| Aspect | Design 1: probe-space separable SH filter (Recommended) | Design 2: pixel-space temporal fresh filter |
|---|---|---|
| Pipeline stage | Between `screen_probe_harmonics.comp` and `screen_probe_integrate.comp` | Inside `if (aged < LongCap)` in `screen_probe_temporal.comp` |
| Granularity | Probe grid (`3,600` probes at 720p) | Render pixels (`921,600` pixels at 720p, young only) |
| Extra passes and buffers | Two small compute dispatches (`harmonicsYoung` H then V), one `~400 KB` scratch buffer, and `age` packed into 6 free bits of `ProbeRecord` | Zero extra passes, zero extra buffers, zero placement changes |
| Spatial kernel | Separable 2D (horizontal then vertical), reach `min(0.4 * maxExtra * sqrt(LongCap/(age+1) - 1), maxExtra)` with `maxExtra = clamp(0.16 * probes.y, 2, 8)` | One-pass 2-axis cross (`+`), `k = -3..+3` at stride `max(round(viewport.y / 30), 8)` (12 taps), mixed by `(1 - aged/LongCap) * (1 - moved)` |
| Normal-map detail | Preserved (filters incident SH before pixel normal evaluation) | Smooths integrated light on young pixels |
| Specular reflection | Smooths diffuse light and rough reflections (`roughness > 0.45`, which blend SH) | Smooths diffuse light and all reflection roughnesses |
| Orbit cabin blotch reduction (frames 0-4 / 5-9) | −17 % / −15 % mean (−18 % to −26 % on seeds without the cache crease hotspot) | −9 % / −7 % mean |
| Orbit cabin edge step rms (frames 0-4 / 5-9 / 10-14) | `1.14 / 0.45 / 0.34` (4 of 5 seeds inside control pairs from frame 5) | `1.27 / 0.50 / 0.37` (3 of 5 seeds inside control pairs) |
| Orbit cabin interior jitter (1-frame / 5-frame) | −16 % / −15 % | −9 % / −8 % |
| Five-seed `ProbeHistoryLagRenderTests` | 11 of 11 pass; seed-37 falling-glow margin `0.0180` | 11 of 11 pass; seed-37 falling-glow margin `0.0119` |
| Settled boil (`boil.py`, frames 500 to 1000) | Unchanged (`1.274` vs `1.274` rms at seed 0) | Unchanged (`1.274` vs `1.274` rms at seed 0) |
| Airlock, moving-lamp, and earth-light lag | Zero added lag (airlock stays 249 frames) | Zero added lag (airlock stays 249 frames) |
| Deck step cost (prototype, 1920 × 1080 at 2/3 scale) | `+0.0185` to `+0.0191 ms` in `harmonics young` (tight against `+0.02 ms`; production can skip settled rows or dispatch indirectly) | `+0.010` to `+0.011 ms` in `screen probes` temporal (9 µs headroom) |

## Measured results of the two designs

All orbit cabin numbers come from one build (`scripts/prototypes.patch`), comparing switches off (`h0`), Design 1 (`h1`, `TERTIUS_PROBE_RESEARCH=64`), and Design 2 (`h2`, `TERTIUS_PROBE_RESEARCH=256`) at the five seeds `0, 37, 101, 211, 503` (`results/bar-designs.txt`).

### Orbit cabin turn (display levels, rows y 380 to 600)

| Measure (5 seeds) | Variant | 0-4 | 5-9 | 10-14 | 15-29 | 30-59 | 60-119 |
|---|---|---|---|---|---|---|---|
| Edge step, rms | Main (`h0`) | 1.41 | 0.58 | 0.42 | 0.40 | 0.37 | 0.23 |
| Edge step, rms | Design 1 (`h1`) | 1.14 | 0.45 | 0.34 | 0.34 | 0.35 | 0.24 |
| Edge step, rms | Design 2 (`h2`) | 1.27 | 0.50 | 0.37 | 0.35 | 0.35 | 0.24 |
| Edge step, control pairs largest | Control | 0.46 | 0.42 | 0.39 | 0.31 | 0.34 | 0.25 |
| Seam step, rms | Main (`h0`) | 0.75 | 0.55 | 0.25 | 0.27 | 0.45 | 0.57 |
| Seam step, rms | Design 1 (`h1`) | 0.39 | 0.39 | 0.30 | 0.18 | 0.40 | 0.56 |
| Seam step, rms | Design 2 (`h2`) | 0.61 | 0.47 | 0.25 | 0.24 | 0.43 | 0.57 |
| Seam step, control pairs largest | Control | 1.73 | 1.60 | 1.46 | 1.00 | 0.72 | 1.14 |
| Blotch, mean over 5 seeds | Main (`h0`) | 3.52 | 2.13 | 1.95 | 1.75 | 1.37 | 0.90 |
| Blotch, mean over 5 seeds | Design 1 (`h1`) | 2.93 | 1.80 | 1.74 | 1.66 | 1.31 | 0.85 |
| Blotch, mean over 5 seeds | Design 2 (`h2`) | 3.22 | 1.98 | 1.85 | 1.71 | 1.35 | 0.89 |
| Blotch, control pairs largest | Control | 2.04 | 2.06 | 1.98 | 1.64 | 2.22 | 2.33 |
| Revealed part, rms | Main (`h0`) | 1.87 | 1.64 | 1.70 | 1.97 | 2.07 | 1.57 |
| Revealed part, rms | Design 1 (`h1`) | 1.92 | 1.74 | 1.80 | 2.07 | 2.14 | 1.60 |
| Revealed part, rms | Design 2 (`h2`) | 1.89 | 1.68 | 1.74 | 2.00 | 2.09 | 1.58 |
| Revealed part, control pairs largest | Control | 1.77 | 1.65 | 1.54 | 1.59 | 2.48 | 2.36 |

Spatial bias over frames 5 to 14 (mean `candidate - h0` over 5 seeds) stays within `−0.25` to `+0.01` levels for Design 1 and `−0.13` to `+0.01` levels for Design 2 across the revealed wall, right border, wall-floor crease, floor, and bottom border, with `0.000` levels on the kept region.

Post-turn temporal boil on the revealed region (per-pixel RMS deviation from each pixel's own centred 15-frame running mean over frames 8 to 48 after the turn, `scripts/heatmap.py turnboil`):

| Seed | Main (`h0`) revealed / kept | Design 1 (`h1`) revealed / kept | Design 2 (`h2`) revealed / kept |
|---|---|---|---|
| 0 | 0.575 / 0.521 | 0.559 / 0.521 | 0.564 / 0.521 |
| 37 | 0.552 / 0.513 | 0.530 / 0.511 | 0.540 / 0.513 |
| 101 | 0.583 / 0.521 | 0.564 / 0.521 | not filmed |
| 211 | 0.562 / 0.503 | 0.549 / 0.503 | not filmed |
| 503 | 0.544 / 0.504 | 0.523 / 0.504 | not filmed |

### What remains in the orbit turn and why

The `blotch` heatmaps (`pictures/blotch-seed0-main-left-design1-right.png`, `pictures/blotch-seed37-main-left-design1-right.png`) show a bright hotspot on the right wall-floor crease (`x 1160 to 1280`) that stays identical between main, Design 1, and Design 2 and lasts through frames 60 to 119. That hotspot comes from hash-grid cache divergence between the turned view and the control (87 % of orbit cabin light arrives through the cache). For the same reason, `revealed` mean rms stays at `1.7` to `2.1` levels on main and on both designs.

A faint 1-pixel vertical line also stays visible at `x 1011` in frame 5 of seed 0 and seed 37 (`pictures/frame5-seed0-main-left-design1-right.png`, `pictures/frame5-seed37-main-left-design1-right.png`). That sharp edge sits on the pixel-exact history age cliff (`age 48` on the left against `age 5` on the right), where the kept side's old histories carry their pre-turn viewport-border state and cache offset while the revealed side averages only its 5 post-turn frames. Design 1 brings 4 of 5 seeds' `edge step` inside the control pair spread from frame 5 on (`seed 0` remains above at `+0.87` in frames 5 to 9 and `+0.63` in frames 10 to 14 because its offset persists through frame 59 at `+0.40`).

### Doorway tests, settled boil, lag films, and deck cost

- `ProbeHistoryLagRenderTests` at all five seeds (`results/doorway-steps.txt`): both Design 1 and Design 2 pass 11 of 11. On the thin falling-glow row (`Glow`, rise −0.004, seed 37), late step drops from `+0.0151` (`f0`, margin `0.0049`; `+0.0203` on main `a12659060`, margin `0.0005`) to `+0.0070` on Design 1 (bound `0.0250`, margin `0.0180`) and `+0.0102` on Design 2 (bound `0.0221`, margin `0.0119`). On `Glow`, rise 0, seed 211 sits at `−0.0303` on Design 1 against bound `−0.0317` (margin `0.0014`) and `−0.0273` on Design 2 (margin `0.0044`).
- Settled view boil (`results/lag-films.txt`, `boil.py` over frames 500 to 1000 of the controls): `1.274` rms (`2.67` p99) at seed 0 and `1.257` rms (`2.61` p99) at seed 37 on main, Design 1, and Design 2 alike (`pictures/boil-settled-seed0-main-left-design1-right.png`, `pictures/boil-settled-seed0-main-left-design2-right.png`).
- Airlock, moving-lamp, and earth-light lag films (`results/lag-films.txt`): the airlock falls below 2 % in 249 frames on main, Design 1, and Design 2. Moving-lamp frame means differ by at most `0.0043` levels (Design 1) and `0.0032` levels (Design 2). Earth-light frame means after frame 180 differ by at most `0.004` levels (Design 1) and `0.001` levels (Design 2).
- Deck walk cost (`results/deck-cost.txt`, `scripts/temporal-upscale-timing.json`, 1920 × 1080 at 2/3 scale, ReadyToRun publish, exclusive GPU lock): in the 5-round bilateral run (`deck-h1`), elevated CPU load on aleph (load average 24 to 43 from other builds) throttled overall GPU frame spans on all three variants (`8.87` to `10.89 ms`). The step timestamps stayed tight: `screen probes: harmonics young` took `0.0185` to `0.0191 ms` on normal-clock runs (`0.0202` to `0.0210 ms` on throttled runs), and Design 2 added `+0.010` to `+0.011 ms` to `screen probes` temporal (`0.2775` to `0.2886 ms`). In the earlier low-load 3-round degree-2 run (`deck-f1`, load 9.0), `harmonics young` took `0.0174 ms` (`+0.016 ms` median frame span) and Design 2 added `+0.0114 ms` (`−0.003 ms` median frame span). The production build of the chosen design needs a clean 5-run `tools/ab-timing/ab_run.sh` check against unmodified `main` (which also measures `screen_probe_place.comp`'s `r.age` read for Design 1).

## Media

- Research comparison heatmaps and videos (`h0` vs `h1` Design 1 and `h2` Design 2): `pictures/boil-settled-seed0-main-left-design{1,2}-right.png`, `pictures/turnboil-seed{0,37,101,211,503}-main-left-design1-right.png`, `pictures/blotch-seed{0,37,101,503}-main-left-design1-right.png`, `pictures/frame{5,10}-seed{0,37}-main-left-design{1,2}-right.png`, `videos/turn-seed{0,37}-main-left-design{1,2}-right.mp4`.
- Shipped production heatmaps, crops, and videos (unmodified `main` `9b45aa0b3` left, production Design 1 right):
  - Settled boil heatmap (`vmax = 2.0` levels): `pictures/boil-settled-seed0-main-left-fix-right.png`.
  - Five-seed post-turn boil heatmaps (`vmax = 1.6` levels, frames 8 to 48): `pictures/turnboil-seed{0,37,101,211,503}-main-left-fix-right.png`.
  - Five-seed revealed-region `turn - control` blotch heatmaps (`vmax = 5.0` levels, frames 5 to 15): `pictures/blotch-seed{0,37,101,211,503}-main-left-fix-right.png`.
  - Plain seam crops (frames 5 and 10 after the turn): `pictures/frame{5,10}-seed{0,37}-main-left-fix-right.png`.
  - Side-by-side 60 fps game-speed videos (frames 1080 to 1379): `videos/turn-seed{0,37}-main-left-fix-right.mp4`.

## Shipped production build

The user settled all three decisions on Design 1: ship the probe-space separable degree-1 local linear SH filter with `PlaneWidth = 0.02` and `LumaSigma = 0.08`, cover diffuse light and rough reflections (`roughness > 0.45`) while leaving low-roughness specular untouched, and scope #377's bar to young-history noise (`blotch`, `edge step`, and post-turn revealed boil) while tracking slow hash-grid cache divergence under #404 and documenting the faint frame-5 age-cliff line.

### Production optimizations

Three clean optimizations cut the deck walk cost from `+0.0185 ms` (prototype) to `+0.005 ms` total GPU frame span against `main` `9b45aa0b3` with zero change to the filter math:

1. Move the per-probe history age read out of low-occupancy `screen_probe_place.comp` (60 workgroups, which paid `+0.009 ms` stalling on cold `lastCounts`) into `screen_probe_harmonics.comp` (3,600 workgroups, full occupancy), reading only the strongest passing reprojection tap on `cell == 0` and storing `age` in the spare `.w` float of the probe's seventh harmonics vector (`writeHarmonics`). This keeps `screen_probe_place.comp` untouched and leaves `ProbeRecord` at full 16-bit pixel coordinates.
2. Dispatch `screen_probe_harmonics_young.comp` immediately before `screen_probe_filter.comp` inside the first two cell-filter passes (`FilterPasses > 0`), sharing `filter`'s existing compute barriers so the 60 tiny workgroups finish inside `filter`'s execution window with no tail wave and zero extra barriers.
3. Store the 3 × 3 neighborhood `minAge` in `harmonicsScratch`'s spare `.w` float during Pass 0 so Pass 1 skips settled and empty probes (`minAge >= 47`) after one float load without repeating the 3 × 3 check or reading `ProbeRecord`.

### Production verification against main 9b45aa0b3

All numbers compare unmodified `main` `9b45aa0b3` against the shipped production build (`results/bar-prod.txt`, `results/lag-films-prod.txt`, `results/heatmaps-prod.txt`, `results/deck-ab-prod.txt`).

| Measure (5 seeds) | Tree | 0-4 | 5-9 | 10-14 | 15-29 | 30-59 | 60-119 |
|---|---|---|---|---|---|---|---|
| Blotch, mean over 5 seeds | Main | 3.08 | 1.59 | 1.48 | 1.30 | 1.01 | 0.66 |
| Blotch, mean over 5 seeds | Fix | 2.42 | 1.23 | 1.17 | 1.09 | 0.91 | 0.65 |
| Blotch, control pairs largest | Control | 1.41 | 1.41 | 1.42 | 1.22 | 1.72 | 1.99 |
| Edge step, rms | Main | 1.44 | 0.96 | 0.73 | 0.56 | 0.33 | 0.21 |
| Edge step, rms | Fix | 1.12 | 0.77 | 0.64 | 0.54 | 0.33 | 0.23 |
| Seam step, rms | Main | 2.04 | 1.47 | 1.22 | 0.95 | 0.56 | 0.52 |
| Seam step, rms | Fix | 1.68 | 1.23 | 1.01 | 0.86 | 0.54 | 0.54 |

- Post-turn revealed boil (`heatmap.py turnboil`, frames 8 to 48, `vmax = 1.6`): drops on every seed (`0.552 -> 0.537` at seed 0, `0.529 -> 0.515` at seed 37, `0.557 -> 0.533` at seed 101, `0.574 -> 0.558` at seed 211, `0.545 -> 0.522` at seed 503), while kept-side boil is unchanged on every seed (`2.246`, `2.294`, `2.266`, `2.284`, `2.330`).
- Settled boil (`boil.py`, frames 500 to 1000 of controls): unchanged across all five seeds (`1.582, 1.563, 1.580, 1.575, 1.599` on `main` vs `1.583, 1.564, 1.580, 1.575, 1.598` on `fix`, with p99 `3.01` to `3.14` vs `3.01` to `3.13`).
- Lag films (`results/lag-films-prod.txt`): airlock falls under 2 % in 248 frames on `main` and 249 on `fix` (`0.132` vs `0.133` at +120, `0.022` vs `0.022` at +240, `0.0118` vs `0.0119` at end). Moving-lamp frame means differ by at most `0.0785` levels (mean pixel diff `0.0634`). Earth-light frame means after frame 180 differ by at most `0.006` levels.
- Deck walk cost (`results/deck-ab-prod.txt`, `tools/ab-timing/ab_run.sh`, 5 interleaved runs, 1920 × 1080 at 2/3 render scale, step timestamps on): GPU frame span without capture pass `8.595 ms` (`main`) vs `8.599 ms` (`fix`), delta **`+0.005 ms` (`+0.1%`, overlapping runs within noise)**, with `screen probes: placement` unchanged, `screen probes: harmonics` `0.086 -> 0.084 ms` (`−0.001 ms`), `screen probes: filter` `0.110 -> 0.114 ms` (`+0.004 ms`), and `screen probes: lag` `0.009 -> 0.007 ms` (`−0.002 ms`).
