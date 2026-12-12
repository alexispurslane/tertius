# Issue 219: what boils on the orbit ceiling

## Summary

- The Earth's light makes the orbit cabin's ceiling boil 5 times as much as the lamps' light alone, measured at each take's own exposure.
- #253 raised the ceiling's boil from 0.940 to 1.148. Its rough reflections read the probes' filtered cells, which are noisier than the irradiance harmonics.
- The hash grid cache is not the source. A frozen cache takes off only 4%. The boil comes from the probes' own rays.
- #219 paused on 2026-12-12 behind #258, which owns the probes' per-pixel filter. The table below is the start for #258's fourth criterion.
- With #258's filter, the Earth-lit ceiling boils at 0.479 and the lamps-only ceiling at 0.125, each at its own exposure (see "After #258's filter").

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

## Reproduction

In the dev shell at the root of this branch, after `dotnet build src/Tertius.Demo -c Release`:

```bash
bash docs/research/issue-219-boil/scripts/take.sh $SCRATCH/main
bash docs/research/issue-219-boil/scripts/take.sh $SCRATCH/frozen TERTIUS_PROBE_CACHE_FREEZE=100
bash docs/research/issue-219-boil/scripts/take.sh $SCRATCH/view1 TERTIUS_PROBE_VIEW=1
EXPOSURE= bash docs/research/issue-219-boil/scripts/take.sh $SCRATCH/lamps TERTIUS_SUN=off
bash docs/research/issue-219-boil/scripts/air.sh $SCRATCH/air
```

`$SCRATCH` stands for a scratch folder. The variants of the history cap edit `HistoryCap` in `screen_probe_temporal.comp` and rebuild. The take's JSON lives on main, in `docs/research/issue-243/scripts/rect-lamps-long.json`.
