# The seam along a region that a turn reveals (#327)

A turn of the eye reveals a part of the view. Its pixels start new histories in the screen probes' temporal filter. On main c4a9c32fd the revealed part stood brighter than the part that the view kept, with a hard line between the two for about 1 s. This folder holds the diagnosis, the fix (the lag match), the measures and the scripts.

All films are Release builds on aleph (RX 9060 XT, RADV) at 1280 × 720, headless, at 60 frames per second and a fixed exposure of −3.64 stops. All levels are display levels, 0 to 255.

## The measures

The film is the orbit cabin's turn of 104.7° to the right at frame 1140 (`scripts/turn-1140.json`). The control is the same film with the eye in the turned view from frame 0 (`scripts/control-1140.json`), so every history of the control is old. The reveal line lies at x 1010 to 1012. Each measure reads the rows y 380 to 600 and gives the turn's film less the control's film at the same noise seed.

| Measure | What it reads |
|---|---|
| Seam step | The mean level of x 1025 to 1065 (revealed), less that of x 965 to 1005 (kept) |
| Edge step | The mean level of x 1013 to 1021, less that of x 1000 to 1008: the 9 columns on each side of the line |
| Revealed | The mean level of x 1030 to 1280 |
| Control pairs | The same measure between two controls of different seeds: the spread that the noise alone gives |

The seeds are 0, 37, 101, 211 and 503 (`TERTIUS_NOISE_SEED`). The windows count frames after the turn.

## The cause

The seam has two parts.

1. The long history trails a light that changes. A long history holds 48 frames. The Earth lights the orbit cabin more each frame: the control's level goes from 85 to 90 over the first 1100 frames, and then by 90.8, 102.0, 105.2, 117.2 and 119.9 at steps of 60 frames around the turn. An old history shows the light of about 47 frames ago. A new history shows the light of its own few frames. So the revealed part stands above the kept part by the change of the light over those frames, and the line between them is as sharp as the reveal. This part has one sign at every seed. It is the mean of the table below: +2.2 levels at the line in frames 5 to 9.
2. A new history holds few frames, so it shows their noise. The noise of the light of one frame is slow across the screen: two bands of 9 columns side by side agree to about 0.92 per frame, and bands 60 columns apart to about 0.4. The mean of a few frames over the revealed part therefore differs from the settled level by a few levels, with a sign that depends on the seed. Films of the light of the frame alone, with no history (`results/seam-fresh-light.txt`), show it: two controls differ over the revealed part by 2.6 to 3.5 levels rms in frames 5 to 29. The same films show that the light of the frame has no step of its own at the line (`results/edge-step-fresh-light.txt`: mean within 0.22, rms 0.24 to 0.55).

Main's numbers, `results/seam-main-c4a9c32fd.txt` and `results/edge-step.txt`:

| Frames after the turn | 0-4 | 5-9 | 10-14 | 15-29 | 30-59 | 60-119 | 120-179 |
|---|---|---|---|---|---|---|---|
| Seam step, seed 0 | +4.07 | +5.42 | +5.33 | +4.45 | +2.91 | +1.86 | +0.77 |
| Seam step, seed 37 | +1.83 | +1.16 | +0.66 | +0.26 | +0.33 | +0.45 | +0.17 |
| Seam step, seed 101 | +0.20 | +1.11 | +1.93 | +1.81 | +1.56 | +0.68 | +0.33 |
| Seam step, seed 211 | +0.12 | +0.61 | +0.81 | +0.39 | +0.22 | +0.29 | +0.63 |
| Seam step, seed 503 | +1.45 | +1.85 | +1.67 | +1.04 | +0.53 | −0.11 | +0.27 |
| Seam step, mean | +1.54 | +2.03 | +2.08 | +1.59 | +1.11 | +0.63 | +0.43 |
| Seam step, control pairs, largest | 1.38 | 1.22 | 1.13 | 0.97 | 0.63 | 0.51 | 0.69 |
| Edge step, mean | +1.94 | +2.16 | +2.08 | +1.70 | +1.21 | +0.59 | +0.29 |
| Edge step, rms over seeds | 2.43 | 2.49 | 2.37 | 1.98 | 1.35 | 0.66 | 0.30 |
| Edge step, control pairs, largest | 0.37 | 0.32 | 0.31 | 0.23 | 0.17 | 0.13 | 0.28 |

## The earlier fixes

- Option A added a share of each history's trend to its long history. At its fastest rate it removed about a third of the seam, and it raised the boil of the settled view.
- Option B gave a new history a start value. A start value from the kept side carries the light of another place (+19 % to +25 % on a floor under a lamp's falloff). A start value from the pixel's own light of the frame keeps its first frame's error for about 1 s.

Both are in the issue's comments.

## The two designs

| Design | What changes | Settled pixels | State per pixel |
|---|---|---|---|
| 1. The lag match | A new history takes the level of the old histories near it | Not touched | The age, 10 bits that were free |
| 2. A pooled trend | Every history loses its lag by a trend that a screen region shares | Take the trend's noise, as with Option A | The age and the trend's share |

Design 1 was the cheaper one and went first as a prototype. It removed the first part of the cause, so design 2 was not built.

## The lag match

Each pixel keeps an age: the frames since its history started, at most 48. The filter's box and motion rules cut a history's frames but never its age.

### The samples

Each frame, the temporal filter (`screen_probe_temporal.comp`) leaves one sample per probe tile and per light for the next frame. The two lights are the diffuse light and the reflection. A probe tile is 16 × 16 pixels, and the sample comes from one pixel of it.

```glsl
vec4 lagSample(Light light, float age, float aged)
{
    float short_ = luminance(light.short_);
    float long_ = luminance(light.long_);
    if (!(short_ > 0.0 && short_ < SceneDisplayLimit && long_ >= 0.0 && long_ < SceneDisplayLimit))
        return vec4(0.0);
    float w = age * age;
    return vec4(w * short_, w * long_, w * short_ * aged, 0.0);
}
```

where

- `light` = the pixel's two histories of one light after this frame: the short history `light.short_`, which holds at most 4 frames, and the long history `light.long_`, which holds at most 48 frames.
- `age` = the pixel's age before this frame, 0 to 48 frames.
- `aged` = the pixel's age after this frame, 1 to 48 frames.
- `short_`, `long_` = the luminance of each history.
- `SceneDisplayLimit` = 2^48, the largest radiance that the renderer shows. The test also fails for a value that is not a number. Such a light gives no sample, because one such sample would reach every pool of the field.
- `w` = the sample's weight, the square of `age`. So the oldest histories decide, and a history that starts this frame counts nothing.
- the result = the short history's luminance times the weight, the long history's luminance times the weight, and the first of the two times `aged`.

### The lag field

Each frame, one compute workgroup (`screen_probe_lag.comp`) makes the lag field from the last frame's samples. The field has 20 × 12 screen regions. For each region it holds two pools, one for each light. A pool is the lag and the age of the old histories near the region. The lag is the share by which a long history trails its light over 48 frames.

1. A region sums the samples of its probe tiles (`regionOf`).
2. A pool sums the regions' sums by a Gaussian of 2 regions, across the rows and then down the columns. So a region that holds no old history, such as the revealed part, takes the pool of the nearest regions that do.
3. A pool's lag and age come from its sums (`poolOf`).

```glsl
vec3 regionOf(vec4 samples)
{
    return vec3(samples.x - samples.y, samples.z, samples.x);
}

vec2 poolOf(vec3 sum)
{
    if (!(sum.z > 0.0))
        return vec2(0.0);
    float lag = sum.x / sum.z * LongCap / (LongCap - ShortCap);
    return vec2(clamp(lag, -MostLag, MostLag), sum.y / sum.z);
}
```

where

- `samples` = the sum of the samples of one region's probe tiles, for one light.
- the result of `regionOf` = the region's three sums. x is the light by which the region's long histories trail its short ones. y is the short histories' light times their age. z is the short histories' light. Each history counts by its weight.
- `sum` = the Gaussian's sum of the regions' sums around one region.
- `LongCap` = 48, the most frames of a long history.
- `ShortCap` = 4, the most frames of a short history.
- `MostLag` = 0.25, the bound of a pool's lag.
- `lag` = the pool's lag. Under a light that rises by the same step `a` each frame to a level `L`, a long history holds `L − 47a` and a short one `L − 3a`. So `sum.x / sum.z` is about `44a / L`, and the lag is about `48a / L`.
- the result of `poolOf` = the pool's lag and the pool's age. The age is the mean of `aged` over the pool's histories, each counted by its weight times its light. A pool without light has a lag of 0 and an age of 0.

A history counts in its pool by its light, because the sums are sums of light. A pool that counted each region by its old histories alone was tried. It is limit 5 below.

The short histories serve as the light because they hold 4 frames of it and their noise is low over a region. A pool that compared the long histories with the light of one frame needed a running mean of 16 frames. That mean trailed too, and it left a third of the step at the line.

### The gain

A history younger than 48 frames reads the field between its regions' centers and takes its light times a gain:

```glsl
float gainOf(float aged, vec2 pool)
{
    float missed = max(1.0 - aged / min(pool.y + 1.0, LongCap), 0.0);
    return 1.0 - missed * pool.x;
}
```

where

- `aged` = the pixel's age after this frame, 1 to 48 frames.
- `pool.x` = the lag of the old histories near the pixel.
- `pool.y` = the age of those histories after the last frame. One more frame gives their age after this frame, at most 48.
- `missed` = the share of the old histories' frames that this history did not see, 0 to 1.
- the result = the factor on the light that the long history takes this frame. It is 1 at the old histories' age.

Under the light that rises by `a` each frame, the mean of `n` frames with these gains is `L − 47a` at every `n`. This is what the old histories hold, so the two sides of the line stand at one level from the first frame on. Only the long history takes the gain. A pixel as old as 48 frames reads no field and blends as it did before.

The pass keeps the size of the probe grid that wrote the samples (`lagGrid` in `ScreenProbePass.cs`, `probe.lagProbes` in the shader). After a clear or a new render size the grid is 0, no region has a tile and the field is 0. So the lag pass never reads samples in the rows of another grid.

## The results

Main is c4a9c32fd. The fix is the lag match at 67e8543ee.

### The orbit turn

`results/seam-fix.txt` and `results/edge-step.txt`, in display levels:

| Frames after the turn | 0-4 | 5-9 | 10-14 | 15-29 | 30-59 | 60-119 | 120-179 |
|---|---|---|---|---|---|---|---|
| Seam step, seed 0 | +0.62 | +2.27 | +2.50 | +2.08 | +1.40 | +1.25 | +0.60 |
| Seam step, seed 37 | −1.26 | −1.59 | −1.50 | −1.23 | −0.60 | +0.08 | +0.08 |
| Seam step, seed 101 | −1.97 | −0.81 | +0.01 | −0.08 | +0.18 | +0.11 | +0.18 |
| Seam step, seed 211 | −0.73 | −0.33 | −0.03 | −0.15 | −0.17 | +0.13 | +0.59 |
| Seam step, seed 503 | −0.69 | −0.34 | −0.44 | −0.66 | −0.52 | −0.50 | +0.21 |
| Seam step, mean | −0.81 | −0.16 | +0.11 | −0.01 | +0.06 | +0.21 | +0.33 |
| Seam step, main's mean | +1.54 | +2.03 | +2.08 | +1.59 | +1.11 | +0.63 | +0.43 |
| Seam step, control pairs, largest | 1.38 | 1.22 | 1.13 | 0.97 | 0.63 | 0.51 | 0.69 |
| Edge step, seed 0 | +0.30 | +1.38 | +1.48 | +1.20 | +0.70 | +0.50 | +0.25 |
| Edge step, seed 37 | +0.88 | −0.47 | −0.77 | −0.68 | −0.25 | +0.06 | +0.13 |
| Edge step, seed 101 | −1.42 | −0.81 | −0.20 | +0.11 | +0.22 | +0.16 | +0.13 |
| Edge step, seed 211 | −0.70 | +0.05 | +0.26 | +0.15 | +0.14 | +0.14 | +0.30 |
| Edge step, seed 503 | −0.25 | +0.34 | +0.32 | +0.16 | +0.15 | +0.06 | +0.19 |
| Edge step, mean | −0.24 | +0.10 | +0.22 | +0.19 | +0.19 | +0.18 | +0.20 |
| Edge step, main's mean | +1.94 | +2.16 | +2.08 | +1.70 | +1.21 | +0.59 | +0.29 |
| Edge step, rms over seeds | 0.83 | 0.76 | 0.78 | 0.62 | 0.36 | 0.25 | 0.21 |
| Edge step, main's rms over seeds | 2.43 | 2.49 | 2.37 | 1.98 | 1.35 | 0.66 | 0.30 |
| Edge step, control pairs, largest | 0.37 | 0.32 | 0.31 | 0.23 | 0.17 | 0.13 | 0.28 |

The first part of the cause is gone. In frames 5 to 9 the mean edge step falls from +2.16 to +0.10 levels, and the largest one from +4.34 to +1.38 (seed 0). The second part of the cause stays. The steps that remain have a sign that depends on the seed, and their rms of 0.76 is above the largest control pair of 0.32.

The revealed part, turn less control:

| Frames after the turn | 0-4 | 5-9 | 10-14 | 15-29 | 30-59 | 60-119 | 120-179 |
|---|---|---|---|---|---|---|---|
| Main, seed 0 | +5.57 | +5.97 | +5.71 | +5.09 | +4.21 | +3.81 | +1.90 |
| Main, seed 37 | +1.62 | +1.27 | +0.24 | −0.15 | +0.33 | −0.11 | +0.37 |
| Main, seed 101 | +3.47 | +2.45 | +3.20 | +3.03 | +2.91 | +2.14 | +1.27 |
| Main, seed 211 | +0.45 | −0.47 | −0.58 | −0.86 | −0.38 | −0.36 | −0.81 |
| Main, seed 503 | −0.33 | +0.22 | −0.06 | −0.74 | −1.40 | −1.05 | +0.60 |
| Main, mean | +2.15 | +1.89 | +1.70 | +1.27 | +1.14 | +0.89 | +0.66 |
| Fix, seed 0 | +1.97 | +2.68 | +2.77 | +2.76 | +2.86 | +3.26 | +1.74 |
| Fix, seed 37 | −1.96 | −1.80 | −2.10 | −1.72 | −0.57 | −0.45 | +0.29 |
| Fix, seed 101 | +1.21 | +0.47 | +1.24 | +1.26 | +1.77 | +1.67 | +1.14 |
| Fix, seed 211 | −0.33 | −1.34 | −1.38 | −1.40 | −0.72 | −0.49 | −0.84 |
| Fix, seed 503 | −2.58 | −2.11 | −2.29 | −2.47 | −2.39 | −1.43 | +0.52 |
| Fix, mean | −0.34 | −0.42 | −0.35 | −0.31 | +0.19 | +0.51 | +0.57 |
| Control pairs, largest | 2.31 | 2.19 | 2.09 | 2.12 | 2.21 | 2.07 | 4.02 |
| Control pairs, rms | 1.36 | 1.26 | 1.19 | 1.10 | 1.12 | 1.07 | 2.04 |

From frame 10 on, the fix's revealed part lies inside the largest control pair at seeds 101 and 211, and at seed 37 from frame 15 on (2.10 against 2.09 in frames 10 to 14). It lies outside at seed 0 through frame 119 and at seed 503 through frame 59. Main lies outside at seeds 0 and 101 through frame 119.

The offsets of seeds 0 and 503 are not in the histories. The films of the light of the frame alone, with no history, show them too (`results/seam-fresh-light.txt`). At seed 0 the revealed part of the turn's film stands 2.0 to 4.3 levels above the control's through frame 119. At seed 503 it stands 2.0 to 3.4 levels below the control's through frame 59. At seed 503 the kept part also stands 1.6 to 2.0 levels below the control's through frame 59, on main and on the fix alike. So the light that reaches the filter differs between the film with the turn and its control at these seeds, and no change of the filter's histories removes that. Two controls' light of the frame differs by as much in the same windows, up to 6.4 levels. So this difference can be the slow noise of the light alone, and it was not traced further.

### Against the bar of the issue

| The bar | The result |
|---|---|
| No seam is visible 5 frames after the turn | Not at every seed. In the still crops of frame 5 (`pictures/`) a faint line remains at seeds 0 and 37. At seeds 101, 211 and 503 the line is at the limit of what the crop shows. At each seed the line is fainter than main's. |
| From frame 10 on, the revealed part stays inside the control's pair-to-pair spread | Met at seeds 101 and 211, and at seed 37 from frame 15 on. Not met at seeds 0 and 503, where the light of the frame itself lies outside. The mean over the seeds goes from +1.70 to −0.35 levels in frames 10 to 14. |
| No added lag in the airlock, moving-lamp and earth-light films | Met. See below. |
| No added boil on the settled view | Met. See below. |
| Deck cost of at most +0.02 ms | Met, with little room: +0.018 ms on the frame span, where the runs of the two trees overlap, and +0.012 ms in the two steps that the fix changes. See below. |

### The boil and the settled view

The boil is each pixel's deviation from its own running mean of 61 frames, over frames 500 to 1000 of the controls (`results/boil-settled-view.txt`). No history of a control is new, so the fix changes nothing there.

| Seed | 0 | 37 | 101 | 211 | 503 |
|---|---|---|---|---|---|
| Main, rms in levels | 1.834 | 1.814 | 1.825 | 1.813 | 1.829 |
| Fix, rms in levels | 1.835 | 1.814 | 1.824 | 1.814 | 1.828 |

The 99th percentile is the same on main and on the fix at each seed, 3.36 to 3.62 levels. Frame by frame, a control of the fix differs from main's by 0.0029 to 0.0033 levels on average, and the frame means differ by at most 0.0021 levels (`results/lag-films.txt`).

### The lag films

`results/lag-films.txt` compares main's film with the fix's, frame by frame.

| Film | Largest difference of the frame means | Mean size of a pixel's difference | The film's own measure |
|---|---|---|---|
| Airlock | 0.071 levels | 0.016 levels | The light falls under 2 % in 162 frames on main and on the fix |
| Moving lamp | 0.005 levels | 0.044 levels | None |
| Earth light | 0.002 levels | 0.002 levels | None |

### The doorway films of the tests

`ProbeHistoryLagRenderTests` films a turn of 20° over a floor before a glowing doorway, at 640 × 360, with a control. Its step is the revealed floor's level beside the line over the control's, less the kept floor's level over the control's. It is a share of the level, not a count of display levels. The young step is the mean over frames 5 to 29 after the turn. `results/doorway-steps.txt` holds every number, with the late step over frames 30 to 59.

| Film | Main's young step, five seeds | The fix's young step, five seeds |
|---|---|---|
| Glow rises by 0.4 % of its first radiance each frame | +0.043 to +0.065 | −0.017 to +0.001 |
| Glow falls by 0.4 % each frame | −0.074 to −0.040 | −0.005 to +0.018 |
| Rising glow and two small lamps (sparkles) | +0.026 to +0.094 | −0.032 to +0.027 |
| Rising glow on a metal floor (the reflection) | +0.054 to +0.078 | −0.003 to +0.018 |
| Rising glow, and a steady panel that lights the revealed floor | +0.018 to +0.041 | −0.006 to +0.005 |
| Steady glow | −0.026 to −0.010 | −0.022 to −0.003 |
| Steady glow and sparkles | −0.039 to +0.031 | −0.037 to +0.032 |
| Steady glow on a metal floor | −0.011 to +0.011 | −0.007 to +0.016 |
| Two small lamps alone (sparkles bring all the light) | −0.71 to +0.60 | −0.71 to +0.57 |

A steady light draws a step on main too, and the fix changes it by less than 1 % of the level. Under the steady glow main's step is negative at every seed, −1.0 % to −2.6 %. So new histories stand a little darker than old ones there, on main and on the fix. The cause was not traced (#377).

### The films of each light's own lag

In the films above, the floor's reflection and its diffuse light change at the same rate. So a filter that gave one light the other light's lag passed every test. Two more films separate the two lights (`results/own-lag-films.txt`). They add two emitters to the doorway film:

- The far wall is a glowing block of 60 m by 60 m and 80 m high, beyond the reveal line, with its near corner 35 m from the eye. The floor beside the line mirrors it. Its radiance is 8, and it rises as the doorway's does, by 0.4 % of its first value each frame.
- The ceiling is a glowing slab of 14 m by 12 m, 4.9 m above the floor, above and behind the eye and outside the picture. It lights the floor from above. Its radiance is 12, and it falls by 0.4 % of its first value each frame.

So the reflection of the floor beside the line rises while its diffuse light falls. One film has the metal floor, which shows the reflection alone. The other has the gloss floor: a white floor of the same roughness that is no metal, which shows mostly the diffuse light. Both films are rows of the theory that compares the step under changing glows with the step under steady glows.

| Film | The fix's young step, five seeds | With the diffuse light's lag for both lights | With the reflection's lag for both lights |
|---|---|---|---|
| Metal floor | −0.012 to +0.005 | +0.053 to +0.064 | The same as the fix |
| Gloss floor | −0.013 to −0.004 | −0.002 to +0.009 | −0.048 to −0.043 |

The fix passes both rows at the five seeds. The filter with the diffuse light's lag for both lights fails the metal floor's row at every seed, by 0.015 to 0.041 above the bound. The filter with the reflection's lag for both lights fails the gloss floor's row at every seed, by 0.015 to 0.026. Main was not filmed on these two films.

Trial films chose the radiances and the time courses (the same file):

- A ceiling 12 times as bright as the far wall made the metal floor's film measure noise: under steady glows its step reached 0.043. Without the ceiling it reached 0.007. With the radiances 8 and 12 it stays under 0.006 at four seeds and reaches 0.022 at one.
- A near tower in place of the far wall, 6 m by 6 m and 10 m high and 10 m from the eye, gave a step of up to 0.039 under steady glows. The far wall at the same radiances gave up to 0.017.
- With a steady far wall, or with a steady ceiling, the two wrong filters failed at 0 to 4 of the five seeds. With glows that change to opposite sides they fail at all five.

### The mutants

`tools/mutate.py` ran 28 hand-chosen mutants of the lag match against `ProbeHistoryLagRenderTests`: 17 in the temporal filter, 9 in the lag pass, the constant `MostLag` and 1 in `ScreenProbePass.cs`. Against the first nine tests, at 67e8543ee, the class killed 17 at seed 0 alone and 18 at the five seeds, and 10 survived.

Five of the 10 gave one light the other light's sample, pool or field. The two films of each light's own lag kill all five at seed 0: four fail the metal floor's row, and one fails the gloss floor's row. So the class kills 23 of 28, which is 82 %, and 22 at seed 0 alone. One film for the same purpose was tried earlier and dropped: a metal floor that reflects the steady doorway, under a rising panel of radiance 40 behind the eye. Under the steady panel its step is already +0.02 to +0.11 at the five seeds, so it measured noise.

The other five survivors ran again at the five seeds, on the merged tree, against the eleven tests. Three survive. Two fail the falling glow's row at seed 37, by 0.0003 of the level. The fix passes that row at that seed by 0.0005, so these two results are the noise of one seed, and they do not count as kills here. The 18 earlier kills did not run again on the merged tree.

| Mutants | The change | Why no test holds it |
|---|---|---|
| 2 mutants | The old histories near a pixel count as 48 frames old, or as one frame younger | The rule acts only while the old histories near a pixel are younger than 48 frames: after a reset, and deep inside a wide revealed part. The films' bands lie beside old histories. The first of the two is one of the results by 0.0003. |
| 1 mutant | A history's first frame takes no gain | It moves the mean of a history of n frames by the lag over n: 2.5 % of the level in frames 5 to 9, and 1.3 % over frames 5 to 29. The tests' bound is 2 % and the size of the steady step, because the noise of a new history's few frames is that large (#377). |
| 1 mutant | The lag without the factor 48 / 44 | The lag becomes 8 % smaller. This moves the young step by about 1 % of the level, under the same bound. |
| 1 mutant | A region sums one tile and not all of its tiles | The pool's mean stays, and only its noise grows. It is the other result by 0.0003. |

The two results by 0.0003 show a thin margin of an old row. On the merged tree the fix's late step under the falling glow at seed 37 is +0.0203, against a bound of 0.0208. Before the merges it was +0.0177 against 0.0212 (`results/doorway-steps.txt`). The suite runs the row at seed 0, where its margin is 0.023. At the five seeds, a later change of the noise can fail this row without a fault in the lag match.

### The deck cost

The deck walk (`scripts/temporal-upscale-timing.json` of the repository) ran headless at 1920 × 1080, which renders at a scale of 2/3. `tools/ab-timing` timed it as an interleaved A/B on aleph with the GPU lock held alone, with 5 runs of 120 frames per tree (`results/deck-cost.txt`).

| Measure | Main | Fix | Difference |
|---|---|---|---|
| GPU frame span without the capture pass, median of 5 runs | 8.786 ms | 8.804 ms | +0.018 ms |
| Step `screen probes: lag`, the lag field | 0.000 ms | 0.007 ms | +0.007 ms |
| Step `screen probes`, the temporal filter | 0.281 ms | 0.286 ms | +0.005 ms |

The runs of the two trees overlap: main's five spans spread over 0.070 ms and the fix's over 0.060 ms. So the difference of the span is within the noise of the run. The two steps that the fix changes add 0.012 ms.

### After the merges of main

The films, the mutants and the deck timing above ran on the lag match at 67e8543ee, on main c4a9c32fd. Main then moved twice, to 661ae5f06 and to 0502d8813, and the branch merged both (95cca9982 and 0abc37c88). Main's changes touch no file of the lag match. ARCHITECTURE.md had one conflict, in the paragraph of the screen probe pass, and the merge keeps both sides. The checks below ran on the merged head 0abc37c88 against main 0502d8813 (`results/after-merge-0502d8813.txt`).

| Check | Result |
|---|---|
| The lag test class at the five seeds, merged head | 9 of 9 pass |
| The same file on main 0502d8813 | 5 of 9 fail, the same five rows as on c4a9c32fd |
| The whole Rendering suite in Checked, merged head, under the shared GPU lock | Total 4034, failed 0, succeeded 4023, skipped 11 |
| The orbit turn at seeds 0 and 37 | Each seam step, edge step and level of the revealed part is within 0.02 display levels of the tables above |
| The deck's GPU frame span, median of 5 runs | Main 8.753 ms, merged head 8.740 ms: −0.013 ms, and the runs overlap |
| The deck's two steps that the fix changes | `screen probes: lag` 0.009 ms, `screen probes` 0.284 to 0.286 ms: +0.011 ms together |

The orbit turn after the merges, in display levels:

| Frames after the turn | 5-9 | 10-14 | 15-29 | 30-59 | 60-119 |
|---|---|---|---|---|---|
| Seam step, main 0502d8813, seed 0 | +5.44 | +5.35 | +4.47 | +2.92 | +1.87 |
| Seam step, main 0502d8813, seed 37 | +1.17 | +0.67 | +0.27 | +0.33 | +0.45 |
| Seam step, merged head, seed 0 | +2.29 | +2.52 | +2.10 | +1.41 | +1.26 |
| Seam step, merged head, seed 37 | −1.59 | −1.50 | −1.23 | −0.59 | +0.09 |
| Edge step, main 0502d8813, seed 0 | +4.34 | +4.20 | +3.46 | +2.16 | +1.10 |
| Edge step, main 0502d8813, seed 37 | +2.18 | +1.28 | +0.75 | +0.67 | +0.42 |
| Edge step, merged head, seed 0 | +1.38 | +1.48 | +1.19 | +0.70 | +0.50 |
| Edge step, merged head, seed 37 | −0.46 | −0.76 | −0.67 | −0.25 | +0.06 |

The seeds 101, 211 and 503, the boil, the lag films and the mutants were not repeated on the merged head.

Main moved a third time, to 58c90147a (#359, the staged load's upload budget), and the branch merged it too. On that tree the lag test class passes 9 of 9 at the five seeds, and the whole Rendering suite under the shared GPU lock gives total 4051, failed 0, succeeded 4040, skipped 11. The films and the timing were not repeated for this merge, because it changes no shader and no file of the screen probe pass.

Main moved a fourth time, to 9bc2028ae (#365, the main view's point from the rasterizer's depth), and the branch merged it at c5d771666. On that tree the lag test class passes 9 of 9 at the five seeds, and the whole Rendering suite under the shared GPU lock gives total 4052, failed 0, succeeded 4041, skipped 11. This merge changes the G-buffer's fragment shader and no file of the screen probe pass. The films and the timing were not repeated for it.

The two films of each light's own lag came after the fourth merge. With them the lag test class passes 11 of 11 at the five seeds, and the whole Rendering suite in Checked gives total 4054, failed 0, succeeded 4043, skipped 11.

Main moved a fifth time, to 1a07c1736 (#261, the own light of the forward pass, #360, the BC7 material textures, and #8, the ray scene's build scratch), and the branch merged it at ec1be7cf6. ARCHITECTURE.md had one conflict, in the list of the trace's passes: main changed item 1 and added item 3, and the branch changed item 2. The merge keeps all three. This merge changes shader files that the screen probe pass's shaders include, among them `frame.glsl`, `gbuffer_surface.glsl`, `lighting.glsl`, `ray_hit.glsl` and `screen_probe.glsl`, whose harmonics' functions move into `harmonics.glsl`. On that tree the lag test class passes 11 of 11 at the five seeds, and each step equals its value before the merge to four decimals. The whole Rendering suite in Checked gives total 4078, failed 0, succeeded 4067, skipped 11. The films and the timing were not repeated for this merge.

Main moved a sixth time, to b24cb9c9f (#388, the deform region's growth in a load's growth of the static vertices, and #387, the test of the probes' cost at a change of the coordinates), and the branch merged it at 1ab32609c with no conflict. The merge changes no shader. In the screen probe pass it adds only `ScreenProbePass.FramesRun`, a count of the probes' frames that one record ran. The test of #387 now reads that count and not a GPU time, so other GPU work beside the suite does not fail it. On that tree the lag test class passes 11 of 11 at the five seeds, and each step equals its value before the merge to four decimals. The whole Rendering suite in Checked gives total 4080, failed 0, succeeded 4069, skipped 11. The films and the timing were not repeated for this merge.

The deck's frame span differs by +0.018 ms in the first timing and by −0.013 ms in this one, and in both the runs of the two trees overlap. So the span cannot show a cost this small. The two steps that the fix changes add 0.012 ms in the first timing and 0.011 ms in this one. A timed run on the first merge is not used: the machine's load average was 16 to 23 from other work, and four of its ten runs show a p95 above 11 ms.

On the first merge (95cca9982), one run of the whole suite failed one test, `ScreenProbeRenderTests.AChangeOfTheCoordinatesAroundAStillCameraCostsTheProbesNoMoreThanTheFramesBeforeIt(change: HomeShift)`. The test bounds one frame's GPU time, and other GPU work ran beside the suite. Alone it passed 6 of 6 times on the merged tree and on main, and the next run of the suite passed (total 4027, failed 0). #387 holds it.

## The limits

1. The noise of a new history's few frames stays. No gain on a pixel's own history removes it, because the light of those frames is all that the pixel has.
2. Under a steady light the lag does not read exactly 0. A short history's rise is limited so that a sparkle does not cut the long history, and a long history's rise is not. So the short histories hold up to about 1 % less than the long ones, and a new history takes a gain a little above 1. On the revealed floor in frames 5 to 14 this makes +0.95 % under the steady glow, +0.2 % with sparkles and +0.5 % on the metal floor (`results/doorway-bands-by-pool.txt`, rows `fix5`). The effect ends when the history is 48 frames old.
3. Where sparkles bring all of the light, the pool's two sums swing from frame to frame, and so does the gain. Under the lamps alone the fix moves the young step by −0.18 to +0.06 against main. Main's own step there has a size of 0.11 to 0.71.
4. A pool takes its light for one surface under one light. A dim surface under a steady light that shares its pool with a brighter surface under a changing light takes that surface's lag. Its new histories then start off their light by that lag, and the error falls to 0 at the age of 48 frames. The doorway film with the steady panel is one such case, and its step stays within 0.6 % of the level. The worst case, a dim surface beside a far brighter one, was not filmed. `MostLag` bounds its error at 25 % in the first frame.
5. A history counts in its pool by its light. A pool that counted each region by its old histories alone was tried, so that a bright region does not decide for a dim one. It read a lag of 1.5 % for the reflection of a steady light, and the revealed metal floor stood 1.25 % too dark (rows `fix0`). The reflection's long history is stored with a 9-bit mantissa. At a blend of 1/48 it moves only when the light is more than about 7 % away, so where the noise is low it stands off its light (`results/rounding-model.txt`, `scripts/simround.py`). The many dim regions decided that pool.
6. At a cut of the whole view with no reset of the renderer, the first frame of the new view takes the lag of the old view's histories, at most 25 %. From the second frame on, the new histories are all of one age and take a gain of 1. This follows from the rule. No film of it was made.

## What comes next

1. The noise of a new history's few frames (limit 1) is the largest part that remains at the line: an edge step of up to 1.5 levels at seed 0. The noise of the light of one frame is slow across the screen, so the old histories just beside the line see nearly the same noise as the new ones. Their long histories over their short ones say how far the last frames stand off the settled level at that place. A field as fine as that noise, about 30 to 60 columns and not 2 regions of 64 columns, could carry this to the new histories. It needs its own diagnosis first: a pool of few histories swings more (limit 3), and the rounding of limit 5 decides a small pool sooner. #377 holds this work.
2. The revealed part still fills in blotches. The noise of the light of one frame is slow across the screen and lasts for tens of frames: over the revealed part, the light of the frame of two controls differs by 2.6 to 3.5 levels rms in frames 5 to 29, with no history at all. A new history shows this noise until it holds enough frames, and most of the revealed part has no old history near it to borrow from. So the second line of the bar cannot be met at seeds 0 and 503 by a change of the histories. The work is on the light before the filter, for example more rays or a wider filter over the probes where the histories are young. #377 holds this work too.
3. The reflection's long history does not follow its light closer than about 7 % where the noise is low (limit 5). This holds on main too, and #378 holds it.
4. The limit on a short history's rise makes the short histories read up to 1 % low (limit 2). A second short history without the limit would remove it, at the cost of state per pixel. A screen region's running mean of the limited share was considered and not built. A region is fixed to the screen, so its mean is stale after a turn, and a turn is when the gain acts.

## The files

| Path | Content |
|---|---|
| `pictures/` | Crops of 480 × 400 at (760, 260), main left and the fix right: 5, 10 and 30 frames after the turn at seeds 0, 37 and 101, and 5 frames after it at seeds 211 and 503 |
| `videos/` | The turn at game speed, main left and the fix right, 300 frames from frame 1080, at seeds 0, 37 and 101. The fix's largest step above the kept part is at seed 0, and its largest step below it at seed 37 |
| `results/seam-main-c4a9c32fd.txt`, `results/seam-fix.txt` | The seam step, the revealed part and the kept part, by seed and window |
| `results/edge-step.txt` | The edge step of main and of the fix |
| `results/seam-fresh-light.txt`, `results/edge-step-fresh-light.txt` | The same measures on films of the light of the frame alone |
| `results/boil-settled-view.txt` | Each pixel's deviation from its own running mean of 61 frames, over frames 500 to 1000 of the controls |
| `results/lag-films.txt` | The controls and the airlock, moving-lamp and earth-light films, main against the fix frame by frame, and the airlock's fall |
| `results/doorway-steps.txt` | The steps of the tests' doorway films on main and on the fix, by film and seed |
| `results/own-lag-films.txt` | The steps of the two films of each light's own lag, on the fix and under the two wrong filters, and the trial films that chose their radiances and time courses |
| `results/doorway-bands-by-pool.txt` | The band levels of the doorway films with a pool by old histories and with a pool by light, from a diagnostic build |
| `results/rounding-model.txt` | A model of a long history stored with a 9-bit mantissa, from `scripts/simround.py` |
| `results/deck-cost.txt` | The timed A/B of the deck, main against the fix |
| `results/after-merge-0502d8813.txt` | The checks on the merged head after main moved: the test class, the suite, the orbit turn at seeds 0 and 37, and the timed A/B of the deck |
| `scripts/` | The two film scripts and the measuring scripts |

To repeat a film:

1. Apply `scripts/noise-seed.patch` to the tree. The demo has no switch for the noise seed, and the patch reads `TERTIUS_NOISE_SEED` for research only. Do not commit it.
2. Build the Release demo.
3. Run `Tertius.Demo --script scripts/turn-1140.json --headless --exposure -3.64 --fps 60 --out <folder>` with `TERTIUS_NOISE_SEED=<seed>`.

`scripts/table.py` gives the seam table, `scripts/edge.py` the edge step, `scripts/boil.py` the boil and `scripts/cmpfilm.py` the frame-by-frame comparison. The airlock's fall comes from `docs/research/issue-243/scripts/fall.py`.
