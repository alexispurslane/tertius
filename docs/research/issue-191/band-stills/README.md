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

#197's reference is the light at a floor point, captured from that point. In its floor rows, this branch gives:

| Scene | Inside the reach, at 5 m | Past the reach, at 8 m |
|---|---|---|
| Orbit cabin | 0.89 of the reference | 0.07 |
| Exit cabin | 0.49 | 24 |
| Deck | 0.74 | 0.79 |

So the larger error lies past the reach, where pixels read the map at the eye as on main. Main's own light inside the reach was not measured against this reference.
