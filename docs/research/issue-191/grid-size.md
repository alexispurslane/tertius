# #91 on the branch: the outer grid at 18 and at 22 cells (#191, AC6)

AC6 asks that the orbit cabin's walls change by no more than about 1 level between an outer grid of 18 and of 22 cells.

## Setup

- Trees: the branch head at 73712b862 and main at 3e0aa5bc3. Each runs at 18 cells, and with
  [outer-22.patch](outer-22.patch) at 22 cells. The patch applies to main unchanged. The bins' offset is the same
  formula on both trees: 64 + 1,152 bytes per cell, so 21,703,744 bytes at 18,840 cells.
- Scripts: `still-orbitcabin.json` (down the cabin's length) and `still-hallway.json` (the window wall, #91's own
  still), both in [../issue-189/scripts/](../issue-189/scripts/).
- Exposure: held at each tree's settled 18-cell stops. The branch takes 4.087962 (orbit cabin) and 4.193879 (hallway).
  Main takes 4.2090797 and 4.3206415. The 18-cell takes at the free and the held exposure agree within 0.02 levels.
- Regions: #189's regions (`regions.py`). Luma is Rec. 709, in levels of 255.

## Region means

| Scene, tree | Region | 18 cells | 22 cells | Change |
|---|---|---|---|---|
| Orbit cabin, branch | frame | 93.39 | 94.21 | +0.82 |
| | top left | 69.92 | 69.93 | +0.01 |
| | top right | 71.57 | 71.57 | 0.00 |
| | floor | 122.74 | 123.70 | +0.96 |
| Orbit cabin, main | frame | 93.31 | 93.05 | −0.26 |
| | top left | 74.57 | 74.57 | 0.00 |
| | top right | 76.29 | 76.29 | 0.00 |
| | floor | 112.81 | 112.50 | −0.31 |
| Hallway, branch | frame | 88.36 | 89.63 | +1.27 |
| | top left | 66.27 | 67.43 | +1.16 |
| | top right | 66.26 | 67.59 | +1.33 |
| | floor | 128.32 | 128.44 | +0.12 |
| Hallway, main | frame | 87.69 | 66.41 | −21.28 |
| | top left | 71.00 | 31.59 | −39.41 |
| | top right | 71.00 | 31.67 | −39.33 |
| | floor | 116.58 | 114.86 | −1.72 |

![Hallway, 18 and 22 cells](grid91-hallway.jpg)
![Orbit cabin, 18 and 22 cells](grid91-orbitcabin.jpg)

In the orbit cabin's still, the top regions lie past the read's reach at both sizes (the map's weight is 0.999 at 18
and at 22 cells). So both grids light them from the map alone, and they cannot change. The hallway still is #91's own
still (#91's exposure of 4.29 stops), in the same cabin of the orbit scene. Its walls are the walls that AC6 names.

## Two causes on the window wall

At the window wall, two things change together when the grid grows.

1. The hand-over moves. The read reaches 7.5 m at 18 cells and 9.5 m at 22 cells. The window wall lies at 7.5 to 8 m
   (Chebyshev distance from the box's center). So it reads the map at 18 cells and the field at 22 cells.
2. The field itself changes. At 22 cells the shell from 9 to 11 m is in the grid. At 18 cells its light enters
   through the border.

[grid-readout.py](grid-readout.py) patches the composite to write the diffuse read's parts. Red is the map's weight
in the diffuse read. Green is the field's diffuse light. Blue is the map's diffuse light. The takes ran at exposure 0
with bloom off, and [grid-regions.py](grid-regions.py) decodes them. Scene units, top left of the wall, on the branch:

| Read reach | Grid | Map's weight | Field | Map |
|---|---|---|---|---|
| 7.5 m (as built) | 18 | 0.999 | 0 | 0.0040 |
| 9.5 m (as built) | 22 | 0.035 | 0.0042 | 0 |
| box edge (span 0) | 18 | 0.035 | 0.0039 | 0 |
| box edge (span 0) | 22 | 0.035 | 0.0042 | 0 |

A research change in the scratch trees separated the two parts in levels: `readShare`'s span went from 1.5 cells to 0.
So the read reaches the box's edge, and the wall reads the field at both grid sizes. Hallway, branch:

| Region | 18 cells | 18 cells, span 0 | 22 cells, span 0 | 22 cells | Hand-over part | Grid part |
|---|---|---|---|---|---|---|
| top left | 66.27 | 65.57 | 67.43 | 67.43 | −0.70 | +1.86 |
| top right | 66.26 | 65.60 | 67.59 | 67.59 | −0.66 | +1.99 |
| middle of the wall (x 0.3 to 0.7, y 0.05 to 0.25) | 100.44 | 103.24 | 103.91 | 103.91 | +2.80 | +0.67 |
| frame | 88.36 | 89.34 | 89.28 | 89.63 | +0.98 | −0.06 |

In the frame the parts do not add up to the whole change: at 22 cells the floor's far edge is in the hand-over band,
and that adds +0.35.

![The two parts](grid91-hallway-parts.jpg)

- The hand-over part is #191's known diffuse step at the read's hand-over (AC1). It has a sign that changes across
  the wall. In the wall's middle the field is 2.8 levels above the map. At the top corners it is 0.7 below.
- The grid part is the field's own dependence on the grid size. With the read at the box's edge, the field at the top
  corners rises by 8% (0.0039 to 0.0042) when the 9 to 11 m shell enters the grid. So the border path gives less light
  for that shell than the cells give. That agrees with AC3's border-path deficit (the deck's field is 24% low, almost
  all in the border path). This measurement does not say which value is right: the map at the eye (0.0040) lies
  between the two fields.
- On main the same two parts are large. Main's field gives almost no diffuse light to this gray cabin. At 18 cells
  the wall reads the map with a weight of 1. At 22 cells it reads the transmission, 0.03, so the map's light falls from
  0.0040 to 0.0001. The hand-over takes 23.4 levels and the grid takes 16.0 (top left: 71.00, 47.57, 31.59).

## Verdict

- In #91's own still (the hallway) the walls change by +1.16 and +1.33 levels. That is about 1 level, so AC6 holds by
  its own words, but not under a strict bar of 1.0. Main changes them by −39.
- In the still down the cabin's length, the walls change by 0.01 levels and the floor by 0.96.
- The window wall's middle changes by +3.5 levels, mostly from the hand-over step of AC1.
- A grid-size part of about +1.9 levels stays at the wall's top corners. It comes from the border path, which gives
  the 9 to 11 m shell less light than the cells do (AC3).
