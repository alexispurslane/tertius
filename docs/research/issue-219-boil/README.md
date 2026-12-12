# Issue 219: what boils on the orbit ceiling

The takes of this record use research switches that main does not hold. Commit e326bd04a on branch `issue-219-earth-boil` holds them (see "Reproduction").

## Summary

- The Earth's light makes the orbit cabin's ceiling boil 5 times as much as the lamps' light alone, measured at each take's own exposure.
- #253 raised the ceiling's boil from 0.940 to 1.148. Its rough reflections read the probes' filtered cells, which are noisier than the irradiance harmonics.
- Before #258, a frozen hash grid cache took off only 4% of the boil, which came from the probes' own rays. With #258's longer history, the cache's slow drift is what remains (see "The map of the boil with #258's filter").
- #219 paused on 2026-12-12 behind #258, which owns the probes' per-pixel filter. The table below is the start for #258's fourth criterion.
- With #258's filter, the Earth-lit ceiling boils at 0.479 and the lamps-only ceiling at 0.125, each at its own exposure (see "After #258's filter").
- Criterion 1 is met by the user's judgment of 2026-12-12: the ceiling's boil of 0.479 is invisible, and the bar is now at or under 0.50. On main 512e4158a the ceiling reads 1.163 against the path trace's 1.171 (−0.7%). The orbit cabin's frame takes 4.758 ms, and the deck's 8.682 ms, 0.08 ms over #254's budget of 8.6 ms (see "The other criteria on main 512e4158a").
- The earlier bar of criterion 1 was 0.25. The pixels' long history at 192 frames with a box that never cuts reaches 0.149: the box cuts the long history on the cache's slow drift (see "The map of the boil with #258's filter").

## Terms

- The take: `docs/research/issue-243/scripts/rect-lamps-long.json`, the orbit cabin from the person's camera, 1200 frames at 1920 × 1080, at a fixed exposure of −2.389354 unless the table says otherwise.
- The boil: #243's 7-window measure, `docs/research/issue-243/scripts/boil_windows.py` on the ceiling's crop 1200:300:360:0. It is the mean over seven windows of 150 frames of each 48 × 48 px block's spread over time, after each frame's mean level is taken out. It is in 8-bit gray levels after tone mapping, so a darker picture scores lower through its level alone. The tables therefore give the crop's mean level beside it.
- The lamps alone: `TERTIUS_SUN=off`, which turns the sun to power 0 (`ResearchLampSwitch`). The Earth and the hull then send no light.
- A frozen cache: `TERTIUS_PROBE_CACHE_FREEZE=100`, which makes every cache cell carry its light over after the probe pass's frame 100. The film's first frame is about frame 33, after the cut's warm-up of 32 frames, so the cache freezes before the first window.

## Measurements

All takes ran on aleph (RX 9060 XT, RADV), Release. A take runs in about 15 s. The same build gives the same values to the third decimal, so a difference between variants is not the noise of a rerun.

| Take | Boil | Standard error | Mean level |
|---|---|---|---|
| main 56d49a3ef (9b2bdf1ca merged) | 1.148 | 0.015 | 101.1 |
| main 5406484f0 (#249 merged, before #253) | 0.940 | 0.021 | 102.7 |
| main with `ScreenTrace.Default`'s MaxRoughness back at 0.5 (before #253) | 0.927 | 0.016 | 102.3 |
| main, auto exposure (settles at −2.459 stops) | 1.154 | 0.013 | 98.4 |
| main, frozen cache | 1.102 | 0.013 | 98.8 |
| main, the probes' diffuse light alone (`TERTIUS_PROBE_VIEW=1`) | 1.026 | 0.016 | 90.2 |
| The lamps alone, at −2.389354 | 0.002 | 0.000 | 3.2 |
| The lamps alone, auto exposure (settles at +3.257 stops) | 0.228 | 0.004 | 94.0 |

At the take's exposure the lamps-only ceiling is black, because the rect lamps shine down and the ceiling sees only their bounce. The Earth's light is 5.7 stops brighter on the ceiling than the lamps' light. At its own exposure the lamps-only ceiling shows about the same mean level as main.

The orchestrator noted that this bar is not like for like: the lamps' light reaches the ceiling as a bounce off the floor, a large lit area, while the Earth's light reaches it through the windows. The bar of #219's first criterion stays open until #258 merges.

### The probes' filter: history cap and spatial passes

These variants change one constant of main 56d49a3ef. The airlock take (`docs/research/issue-243/scripts/airlock-close.json` and `fall.py`) measures the lag: the frames after the close order until the chamber stays under 2% of its open level.

| Variant | Boil | Standard error | Airlock frames |
|---|---|---|---|
| main: history cap 12 (`screen_probe_temporal.comp`), 2 filter passes | 1.148 | 0.015 | 164 |
| 3 filter passes (`TERTIUS_PROBE_FILTER_PASSES=3`) | 0.957 | 0.016 | not taken |
| 4 filter passes | 0.824 | 0.017 | not taken |
| History cap 24 | 0.752 | 0.010 | 180 |
| History cap 48 | 0.459 | 0.007 | 216 |

The history cap reduces the boil much more than the extra filter passes do. A longer history that holds only while the new light stays within its noise could keep the lag of main. #258 owns that filter, so this branch builds none of it.

## After #258's filter

#258 merged a per-pixel history of the probes' light that holds 48 frames where the light holds and follows a change within a few frames. These takes run on main 70ed31b74 and on that main with #258's head 4003fa984 merged, each with this branch's research switches. "Own exposure" is the auto exposure's settled value, read from the last frame of `exposure.json`.

| Take | Main 70ed31b74 | With #258 | Mean level, with #258 |
|---|---|---|---|
| The Earth's light on, at −2.389354 | 1.148 ± 0.015 | 0.491 ± 0.018 | 99.0 |
| The Earth's light on, at its own exposure (main −2.442, with #258 −2.400 stops) | 1.139 ± 0.016 | 0.479 ± 0.019 | 98.9 |
| The lamps alone, at −2.389354 | 0.002 | 0.002 | 3.2 |
| The lamps alone, at their own exposure (main +3.258, with #258 +3.269 stops) | 0.230 ± 0.004 | 0.125 ± 0.003 | 93.9 |

- #258's filter cuts the Earth-lit ceiling's boil to 0.42 of main's and the lamps-only ceiling's to 0.54 of main's.
- With #258, the Earth's light still boils 3.8 times as much as the lamps alone, each at its own exposure: 0.479 against 0.125. On main the ratio was 5.0.
- The two ceilings show the same mean level at their own exposures, 98.9 and 93.9, so the 8-bit measure compares them at about the same brightness. The light reaches them by different paths: the lamps' light is a bounce off the lit floor, and the Earth's light comes through the windows.

[videos/orbit-lamps-left-earth-right.mp4](videos/orbit-lamps-left-earth-right.mp4) shows the 1200-frame take with #258 at game speed: the lamps alone on the left and the Earth's light on the right, each at its own exposure, at half size. [videos/orbit-ceiling-lamps-top-earth-bottom.mp4](videos/orbit-ceiling-lamps-top-earth-bottom.mp4) shows the measured ceiling crop at full size: the lamps alone above, the Earth's light below.

## The map of the boil with #258's filter

The orchestrator set criterion 1's bar at 0.25: the Earth-lit ceiling's boil at its own exposure, twice the lamps alone. These takes split the 0.479 of main 4b9ef6718. Each changes one part of that tree, and each runs at its own exposure with the Earth's light on. "Pixel cap" is the long history's cap in `screen_probe_temporal.comp` (`LongCap`, 48 on main). "Cache samples" is the cache cell's running mean (`CacheMaxSamples`, 8 on main), in updates: a cell updates every other frame. The airlock column gives the frames after the close order until the chamber stays under 2% (`air.sh`). 300 means that it did not get there within the take.

| Take | Boil | Mean level | Airlock |
|---|---|---|---|
| main (pixel cap 48, cache samples 8) | 0.479 ± 0.019 | 98.9 | 160 |
| The probes' diffuse light alone (`TERTIUS_PROBE_VIEW=1`) | 0.574 ± 0.020 | 98.3 | |
| The probes' reflection alone (a research view 4, at +2.17 stops) | 2.682 ± 0.081 | 71.2 | |
| Cache frozen after frame 100 | 0.392 ± 0.007 | 97.8 | |
| 3 spatial filter passes | 0.423 ± 0.021 | 98.8 | |
| 4 spatial filter passes | 0.382 ± 0.014 | 98.5 | |
| Guiding off | 0.606 ± 0.028 | 98.8 | |
| Pixel cap 4: the short history alone | 1.971 ± 0.015 | 98.9 | |
| Pixel cap 96 | 0.396 ± 0.030 | 98.9 | |
| Pixel cap 192 | 0.441 ± 0.048 | 98.7 | |
| Pixel cap 192, cache frozen | 0.185 ± 0.005 | 97.7 | |
| Cache samples 32 | 0.399 ± 0.005 | 99.2 | 300 |
| Cache samples 64, pixel cap 96 | 0.272 ± 0.007 | 99.1 | 300 |
| Cache samples 64, pixel cap 192 | 0.219 ± 0.008 | 98.9 | 300 |
| Cache frozen, pixel cap 96 | 0.248 ± 0.008 | 97.7 | 300 |
| The box never cuts (`BoxWidth` 10⁶), pixel cap 48 | 0.426 ± 0.009 | 99.0 | |
| The box never cuts, pixel cap 96 | 0.254 ± 0.008 | 99.0 | |
| The box never cuts, pixel cap 192 | 0.149 ± 0.008 | 99.2 | |

A prototype gave each cache cell #258's two histories and box (a long cap of 4, 32 or 64 updates). It boiled more than a plain mean of the same length (0.518 against 0.399 at 32 updates), slowed the airlock to 239 to 251 frames, and raised the ceiling's level to 108.8. A cell's update is one ray, whose heavy-tailed light cuts the box on noise, and the cells read each other's light, so a long history at each bounce slows the fall even where the box cuts. The prototype is not kept.

What the map shows:

- The pixels' long history averages the probes' own noise as expected: the short history alone boils at 1.971, and a cap of 48 at 0.479.
- A longer pixel cap gains little with the box on (0.396 at 96, 0.441 at 192), but much with the box off (0.254 at 96, 0.149 at 192). The cache's cells change slowly, over about 16 frames, across patches of a cell's size. The box measures the noise as the fresh light's step from the short history, frame by frame, so it does not hold that slow drift, and the drift cuts the long history.
- So the cure lies in the box: it must hold the cache's slow drift and still cut where the light really changes, as the airlock's light does. #219 resumes there after #270.
- The probes' reflection boils far more than their diffuse light (2.682 alone). #270, the probe-tile squares in the deck floor's reflection, may share that cause.

## The map by part on main 512e4158a

Main 512e4158a holds #258's filter, #270's holds, #272's packed counts and #277's follow weight. The map takes every variant at the full image's settled exposure, −2.409131 stops, so that each part's boil reads in the same units as the whole. The earlier map took each view at its own exposure: the reflection alone at +2.17 stops boiled at 2.682, but that view brightened a small part of the light to the full image's gray level. Main has views 1, 2 and 4. Views 5 and 6 are research switches of commit e326bd04a. With `TERTIUS_PROBE_VIEW`, 1 shows the probes' diffuse light alone, 2 the direct light alone, 4 the indirect reflection alone, 5 the full image without the indirect reflection, and 6 the full image without the indirect diffuse light.

| Take | Boil | Standard error | Mean level |
|---|---|---|---|
| Full image, its own exposure | 0.500 | 0.018 | 98.9 |
| The lamps alone, their own exposure (+3.268 stops) | 0.124 | 0.002 | 93.9 |
| Full image | 0.499 | 0.017 | 98.3 |
| The direct light alone | 0.000 | 0.000 | 0.0 |
| The indirect diffuse light alone | 0.515 | 0.020 | 89.3 |
| The indirect reflection alone | 0.174 | 0.004 | 8.9 |
| Without the indirect reflection | 0.510 | 0.020 | 92.5 |
| Without the indirect diffuse light | 0.174 | 0.004 | 12.0 |
| Cache frozen after frame 100 | 0.396 | 0.005 | 95.4 |
| Cache frozen, without the indirect reflection | 0.402 | 0.005 | 89.7 |
| Cache frozen, without the indirect diffuse light | 0.125 | 0.002 | 11.6 |
| The box never cuts (`BoxWidth` 10⁶) | 0.448 | 0.009 | 98.3 |
| The box never cuts, without the indirect reflection | 0.461 | 0.011 | 92.5 |
| The box never cuts, without the indirect diffuse light | 0.137 | 0.002 | 12.1 |
| The box never cuts, cache frozen | 0.384 | 0.005 | 95.5 |

What the map shows:

- **The ceiling takes no direct light, and its boil is its indirect diffuse light.** Without the reflection the boil stays 0.510, and the diffuse light alone boils at 0.515. The reflection carries 9% of the ceiling's level and adds nothing that the measure sees.
- **The probes' own rays make most of it.** With the cache frozen and the box never cutting, the ceiling still boils at 0.384. That is the noise of the probes' rays after the 48-frame history. Its square is 59% of the full image's square, 0.147 of 0.249.
- **The cache's drift makes the rest, partly through the box.** The cache's drift alone adds 0.053 to the square with the box off (0.448 against 0.384), 21%. With the box on it adds 0.092 (0.499 against 0.396), 37%. So 16% of the square comes from box cuts that the cache's drift triggers. With the cache frozen, the box's cuts add only 4% (0.396 against 0.384).
- **No single part reaches the bar.** The bar of 0.25 is a square of 0.0625. The probes' own rays alone give 0.147, 2.4 times as much. A cure must cut the noise of the probes' diffuse light on the ceiling to about two thirds of its amplitude even with a still cache, and it must also hold the cache's drift.

## The other criteria on main 512e4158a

On 2026-12-12 the user watched `videos/orbit-ceiling-lamps-top-earth-bottom.mp4` (boil 0.479) and could not see the boil. So criterion 1 is met, and its bar is now a boil at or under 0.50. #219 builds no cure. The map above stays as the record.

### The ceiling's level against the path trace (criterion 2)

The take is #242's `docs/research/issue-242/scripts/orbitcabin.json` at −1.6 stops with `TERTIUS_PROBE_VIEW=1`, `--in-flight 1` and `--bloom off`. `docs/research/issue-242/scripts/patches.py` gives the ceiling patch's mean over stills 8 to 23. The trace is #242's trace of the same script (main 3a6eeca63's scene, which has not changed since).

| Light on the ceiling patch | Main 512e4158a | Path trace | Engine against trace |
|---|---|---|---|
| Every bounce | 1.163 ± 0.025 | 1.171 ± 0.013 | −0.7% |
| First bounce (`TERTIUS_PROBE_CACHE=0`) | 0.432 ± 0.005 | 0.531 | −19% |

The total is within 3% of the trace. The first bounce is still 19% under the trace's, and the cache's later bounces make up for it. #248 owns that split. `results/level-patches-512e4158a.txt` has the floor and back wall as well.

### The frame (criterion 3)

#254's timing on aleph (RX 9060 XT, RADV): `tools/ab-timing/ab_run.sh`, the ReadyToRun publish of main 512e4158a, 5 runs with the exclusive GPU lock, and `docs/research/issue-254/scripts/shares.py`. The deck is `scripts/temporal-upscale-timing.json` at −0.04 stops, and the orbit cabin `scripts/ter-kh4g-rect-lamps-timing.json` at −2.3. Both run at 1920 × 1080 and 2/3 render scale.

| Scene | Frame span without capture | Runs | Budget |
|---|---|---|---|
| Deck | 8.682 ms | 8.639 to 8.709 | 8.6 ms |
| Orbit cabin | 4.758 ms | 4.752 to 4.767 | 8.6 ms |

The orbit cabin is well inside the budget. The deck is 0.08 ms (1%) over it. #219 adds nothing to main's frame: it merges only this record, and its research switches stay on commit e326bd04a. The deck's remaining 0.08 ms belongs to #254, which is still open. The full share tables are in `results/deck-main-512e4158a.md` and `results/orbit-main-512e4158a.md`. Against #254's table after its static depth (8.767 ms), the probes' integration grew from 0.444 to 0.532 ms with #258's filter.

### No authored openings (criterion 4)

The Earth's light reaches the ceiling through #243's guiding and #227's hash grid cache. Neither reads marked openings, rooms or per-scene data. #219 merges only this record. Its research switches (`TERTIUS_PROBE_VIEW` 5 and 6, `TERTIUS_PROBE_CACHE_FREEZE`, `TERTIUS_SUN`) stay on commit e326bd04a.

## Reproduction

Main holds this record but not the research switches that its takes use (`TERTIUS_PROBE_VIEW` 5 and 6, `TERTIUS_PROBE_CACHE_FREEZE`, `TERTIUS_SUN`). Commit e326bd04a on branch `issue-219-earth-boil` holds them. To take the measurements again, check out that commit. Then, in the dev shell at the root of the tree, after `dotnet build src/Tertius.Demo -c Release`:

```bash
bash docs/research/issue-219-boil/scripts/take.sh $SCRATCH/main
bash docs/research/issue-219-boil/scripts/take.sh $SCRATCH/frozen TERTIUS_PROBE_CACHE_FREEZE=100
bash docs/research/issue-219-boil/scripts/take.sh $SCRATCH/view1 TERTIUS_PROBE_VIEW=1
EXPOSURE=-2.409131 bash docs/research/issue-219-boil/scripts/take.sh $SCRATCH/view5 TERTIUS_PROBE_VIEW=5
EXPOSURE= bash docs/research/issue-219-boil/scripts/take.sh $SCRATCH/lamps TERTIUS_SUN=off
bash docs/research/issue-219-boil/scripts/air.sh $SCRATCH/air
```

`$SCRATCH` stands for a scratch folder. The variants of the history cap edit `HistoryCap` in `screen_probe_temporal.comp` and rebuild. The take's JSON lives on main, in `docs/research/issue-243/scripts/rect-lamps-long.json`.
