# The band past the read's reach: main against #191 (early check)

**Result: the band is plainer than on main in both cabins, weaker in the walk, and about the same on the deck.** This check ran before the final head, so the gate still needs stills of the final head.

Main is 3e0aa5bc3. The new stills of the cabins and the deck are #197's takes of this branch at 17fa3e53d, each at its own settled exposure. The walk is frame 30 of the films of main and of 09fb99895, held at 4.043 stops. The engine code of 09fb99895, 17fa3e53d and 45885abdc is the same. Main is on the left in every picture.

## The step over the hand-over band

The table gives the median display level (Rec. 709 luma, 0 to 255) of the floor 7.5 to 8 m from the camera, minus its level at 6 to 6.5 m. Distances are the largest of the three axes' distances. Pixels read the light volume alone up to 6.5 m and the map at the eye alone from 7.5 m. A part of each step is the real fall of the light with distance, the walk's bloom included.

| Scene | Part of the picture's width | Main | #191 |
|---|---|---|---|
| Orbit cabin | 0 to 0.2 (0.8 to 1 is the same) | -5.2 | **-19.9** |
| | 0.2 to 0.4 | +5.7 | -8.0 |
| | 0.4 to 0.6 | +11.2 | +0.7 |
| Exit cabin | 0.2 to 0.4 | +107.9 | **+141.0** |
| | 0.4 to 0.6 | +93.9 | **+114.4** |
| Deck | 0 to 0.2 | +26.8 | +29.7 |
| | 0.2 to 0.4 | +23.0 | +23.4 |
| | 0.4 to 0.6 | +17.7 | +15.2 |
| | 0.6 to 0.8 | +12.2 | +12.1 |
| | 0.8 to 1 | +9.9 | +12.0 |
| Walk, frame 30 | 0.2 to 0.4 | +78.7 | +52.7 |
| | 0.4 to 0.6 | +39.0 | +22.9 |
| | 0.6 to 0.8 | +75.2 | +48.5 |

`band.py` gives every row, the walls and the ceiling too. In the exit cabin, two of the four wall and ceiling rows are weaker than on main and two are plainer.

## Which change did it

`bis.py` gives the same steps for the branch's commits up to e52dc3dfe. 829327e27 brings the cabins to about the values of today. It makes two changes, which were not measured apart:

- A pixel inside the reach no longer adds the map at the eye on top of the field.
- Gray surfaces keep their whole bounce light. On main they kept 2%.

## Which side is wrong

#197 traced the light at points on the floor on the CPU, with every bounce (`docs/research/issue-197/README.md` at b185f05ff, "The path-traced reference", every number in `path-traced-rows.txt` there). This branch gives these shares of the traced light. 1 is right.

| Scene | Inside the reach, at 5 m | Past the reach, at 8 m |
|---|---|---|
| Orbit cabin, the lamps alone | 0.30 | 0.03 |
| Exit cabin | 1.02 | 33 |
| Walk, frame 30 | 0.14 | 0.33 |

- The orbit cabin's row comes from #208 (`docs/research/issue-208/results/pixel_read.txt` at dab9cdc3c), measured on c2fd558e8. The wide fade is in that commit, but it changes nothing at 5 m and at 8 m. #197's trace gave 0.20 and 0.02. There the sun grazed the window sills and lit a strip of a few millimeters that the engine's shadow map cannot resolve. So its reference was about 1.4 times too bright.
- In both cabins, the larger error lies past the reach, where pixels read the map at the eye as on main.
- In the walk, the larger error lies inside the reach. The volume loses light there and in the orbit cabin. That fault gets its own issue.
- With Earth's light, the orbit cabin's floor gets about 40 times more. The eye does not see Earth there, and neither side of the band has that light.
- The deck has no traced reference. Against #197's older reference, which holds direct light and one bounce, it gives 0.74 at 5 m and 0.79 at 8 m.
- Main's own light inside the reach was not measured against either reference.

The first version of this section used the older reference for the cabins too. It gave the orbit cabin 0.89 at 5 m and 0.07 at 8 m, and the exit cabin 0.49 and 24. More than half of the light on the orbit cabin's floor has met three or more surfaces, so 0.89 was far too high.
