# The cockpit before and after the fix of #49

The 1:41 cockpit shot at ramp B (#42's rule) as two stills: the stack's head before the merge of the #49 fix
(93b4613e8) and the merge commit (a97beb71b). Both are frozen-world stills (`cockpit-still.json`, the cockpit cases'
script with a capture at its end) at the fixed exposure of 6.0043726 stops (`cockpit-*-exposure.json`), 1280 × 720,
Release, with the rebuilt shuttle of the asset fix (model.glb sha1 64fb93f09e83…).

| Picture | What it shows |
|---|---|
| `cockpit-before.png`, `cockpit-after.png` | the pair |
| `cockpit-difference-x16.png` | the absolute difference of the display PNGs, times 16 |
| `cockpit-crops.png` | top: the left ceiling strut (480 × 300 at 60, 0), before left and after right; bottom: the lit face beside the console's display (240 × 150 at 880, 400, doubled) |

`cockpit_pair.py` measures the pair. The stills hold no scene-linear frame, so it decodes the PNGs' sRGB curve: the
figures are tone-mapped light, not scene radiance. The regions are those of the cockpit cases
(`docs/research/cockpit-helmet-light/tools/cases_table.py`).

| Region | Before | After | Change |
|---|---:|---:|---:|
| Frame mean | 0.21238 | 0.21154 | −0.39 % |
| Overhead panel (120 × 130 at 770, 65) | 0.04083 | 0.04174 | +2.25 % |
| Left wall (200 × 150 at 20, 350) | 0.08136 | 0.08187 | +0.63 % |
| Cabin floor (200 × 80 at 700, 600) | 0.58473 | 0.58474 | +0.00 % |
| Console beside the display (30 × 25 at 852, 515) | 0.33967 | 0.33911 | −0.16 % |
| Dark canopy (150 × 100 at 1100, 150) | 0.00520 | 0.00538 | +3.36 % |

- The largest change of the four regions is the overhead panel: +2.25 %.
- The largest change of an 8 × 4 tile is darker: the tile at x 160 to 319, y 0 to 179 loses 14 %. It holds the
  underside of the left ceiling strut, which faces down, away from the cabin lamp. Before the fix, the strut's unlit
  face read the light of its lit face (#49). The tile at x 960 to 1119, y 360 to 539, the lit face beside the console's
  display, loses 5.7 %.
- Of the pixels above 1 % of the frame mean, 9.8 % get darker by more than 1 % and 24.2 % get brighter by more than 1 %.
  The 1st, 50th and 99th percentiles of the per-pixel change are −39 %, 0 % and +15 %.
- So the regions that the cockpit cases watch change by at most a few percent, and the strut's underside gets darker.
