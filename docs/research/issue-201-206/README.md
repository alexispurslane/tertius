# The read's block: a post's lobe and a wall foot's slit (#201, #206)

A pixel reads the light volume along lines to the field points of the cells around it. Each plane on a line blocks a share of it, the plane's block in the read ("THE READ'S BLOCK" in `volume.glsl`). Both bugs were a wrong share of one plane on the 1 m grid, too large at a post and too small at a hull's fold. One rule in the reduce pass now chooses the share, and the pixel's read takes it from the plane's word. ARCHITECTURE.md describes the rule.

In the pictures with three columns, main (3e0aa5bc3) is left, #191's branch (45885abdc) is in the middle and the fix is right. Each scene holds one exposure: 4.0428934 stops for #189's walk and 0.18621826 for the cabin.

## The causes

- The slit, walk frame 18. Only the 1 m grid reads there. The hull is one two-sided sheet that folds by 51° inside one bin of cell (13, 6, 4). The bin's mask covers the line whole, but its flatness gave it a block of 0.67. So 13% to 19% of the line passed to cells (13, 7, 4) and (13, 7, 5) outside, whose light is 63 to 69 against about 0.01 inside. The line does start in front of the plane, so the issue's first hypothesis is wrong.
- The lobes, cabin still and walk frame 110. Only the 1 m grid blocks there. The post is 5 cm wide, and a mask column of the 1 m grid is 25 cm wide. At frame 110, cell (7, 6, 5) holds the post in four planes: slots 1 and 2 face along z (touch mask 2220, centers 2200), and slots 3 and 4 face along x (touch mask 0e00, no centers). Each closes whole columns. The cabin has the same pattern in cells (9, 7, 12) and (9, 7, 14).
- No finer grid reaches the slit or the posts of frame 110, so a test against finer planes cannot fix either.

## The pictures

![The slit at the wall's foot, walk frame 18](slit-18.png)
![The posts in the cabin still](posts-cabin.png)
![The left post, walk frame 110](posts-110L.png)
![The right post, walk frame 110](posts-110R.png)

`walk-191-left-fix-right.mp4` is the whole walk at game speed, #191's branch left and the fix right.

`other-surfaces.png` shows other places that changed. The top row is the foot of the wall at frame 18, where a dotted dark line one pixel wide comes back that main has too. The other rows are the cabin: the dark squares on two panels and the dark streak beside a window are gone.

`steps.png` shows the three places where the fix steps more than #191's branch between frames, #191's branch over the fix. At frames 72 to 78 the wall steps in both when the grid moves, and the dark shapes after the step are gone. At frames 106 to 111 the hard wedge between the walker's feet is gone until frame 111, where a faint one is left. At frames 99 to 104 the dark nook behind a panel brightens at the grid's move, and stayed dark before.

## The numbers

The slit's pixels are the 88 of the issue, in Rec. 709 luma of 255 levels. The issue's target is their mean with the two cells outside left out, 96.3.

| | main | #191's branch | Fix |
|---|---|---|---|
| Mean of the slit's pixels | 107.6 | 241.0 | 96.0 |

The blind weight is the share of a pixel's read that no grid sees. A pixel counts as blind over 0.3, and a hard step is two neighbor pixels that differ by more than 1/2. The values come from each build's own planes and light at that frame, with the read replayed on the CPU.

| Place | Blind pixels, #191's branch | Fix | Hard steps, #191's branch | Fix | Largest step, #191's branch | Fix |
|---|---|---|---|---|---|---|
| Cabin, the posts' crop | 631 | 0 | 114 | 0 | 0.94 | 0.00 |
| Walk 110, the posts | 790 | 73 | 182 | 0 | 0.94 | 0.46 |
| Cabin, whole frame | 3537 | 1625 | 960 | 622 | | |
| Walk 18, whole frame | 6771 | 1134 | 1300 | 685 | | |
| Walk 28, whole frame | 10542 | 3443 | 1944 | 964 | | |
| Walk 33, whole frame | 11621 | 4143 | 1830 | 1112 | | |
| Walk 110, whole frame | 1946 | 387 | 716 | 213 | | |

The deck, the orbit cabin and the closed hallway are the same to the pixel. In the crowd no pixel changes by more than 16 levels, and no 40-pixel tile by more than 0.2. The mean second difference of the walk's tiles over time is 3.047 levels, against 3.073 on #191's branch.

GPU time on aleph at 2/3 render scale, medians of 5 runs against #191's branch. The budget of the frame is 8.6 ms.

| Scene | Frame, #191's branch | Frame, fix | Difference | Of it the planes pass |
|---|---|---|---|---|
| Deck | 6.974 ms | 7.000 ms | +0.026 ms | +0.031 ms |
| Cabin | 8.078 ms | 8.161 ms | +0.083 ms | +0.057 ms |
| Crowd | 7.074 ms | 7.132 ms | +0.058 ms | +0.059 ms |

The runs of the deck and of the crowd overlap between the two builds. The first form of the final rule looked at all 27 cells and added 0.142 ms to the planes pass in the cabin and 0.135 ms in the crowd. These steps made it cheaper, and all 640 frames of the seven scenes stayed the same to the pixel:

| Step | Added to the planes pass, cabin | Crowd |
|---|---|---|
| All 27 cells | 0.142 ms | 0.135 ms |
| Only the cells that can change the block | 0.097 ms | 0.097 ms |
| A board of 8 × 8 bits in place of 12 rows | 0.079 ms | 0.086 ms |
| No branch in the loop over three bins | 0.057 ms | 0.059 ms |

One more step gained nothing: a second loop over the planes that need their neighbors (0.084 and 0.087 ms, against 0.080 and 0.086 ms without it in the same runs).

## On #191's newest head

The pictures and the film compare with 45885abdc, so that they show this change alone. #191's branch then moved to c2fd558e8, with steadier lines at the grids' borders and a wider fade to the map. On the merge of the two (fbe304349), both faults stay gone (`merged-head.png`: main, c2fd558e8, the merge).

| | c2fd558e8 | The merge |
|---|---|---|
| Mean of the slit's 85 pixels over 215 levels on 45885abdc | 241.9 | 96.5 |
| Frame, deck | 7.007 ms | 6.999 ms |
| Frame, cabin | 8.096 ms | 8.162 ms |
| Frame, crowd | 7.053 ms | 7.111 ms |

The Rendering suite passes on fbe304349: in Checked 4659 of 4677 tests pass and 18 are skipped, and in Release 4658 of 4676 pass and 18 are skipped.

## The rules that did not work

1. The plane carried straight on. The first rule took the columns whose third of their cell lies within a third of a cell of the plane, carried on past the cell. The hull folds by 80° just above cell (11, 9, 5), so the carried plane missed its other side by about 2 cm. The hull's lip counted as slender and blocked 1/5 of the lines to a light of 88. `first-rule-slit.png` shows frames 28 and 33: #191's branch, the first rule, the final rule. A comparison of tile means over the walk missed this slit. The comparison of each tile over time found it.
2. A slender part that blocks by its measured area. A grid that captures a surface counts a whole column where the surface covers the column's center. A post 5 cm wide over a center then measures as a full column, and the lobe comes back.
3. Two neighboring centers as a wide part in every bin. A restricted bin sets a center for two of the finer grid's four centers, so a post at (0.1, 0.06) m counted as wide, and the seen part stepped by 0.116 between places. The bin's area now has to fill its center columns by 3/4, and the step is 0.033.

`SheetSlack` is the most that two planes of one sheet differ in height halfway between their places, in cells. The sweep replays the read of #191's branch with each value. A new leak is a pixel that reads over 4 times the frame's median light more than the traced lines give and than #191's branch read.

| `SheetSlack` | Blind pixels at walk 18, 28, 33, 110 and the cabin | New leaks, same order |
|---|---|---|
| 1/6 | 955, 1139, 1440, 354, 1626 | 6, 246, 297, 36, 25 |
| 1/4 | 1090, 1598, 2001, 378, 1626 | 6, 4, 5, 36, 25 |
| 1/3 | 1285, 1694, 2117, 799, 1626 | 6, 4, 5, 1, 25 |
| 1/2 | 2471, 3274, 3776, 882, 1772 | 8, 4, 7, 1, 25 |

## What is left

- 25 pixels at the top edge of the cabin still read 2.0 to 2.2, where the traced lines give 0.1 to 0.2 and #191's branch gave 0.4 to 0.8. Most lie on near-black paint.
- At frames 28 and 33, 119 and 135 pixels of a sunlit surface read about 4% brighter than on #191's branch.
- A few hundred pixels per walk frame read ordinary room light where the traced lines are closed.
- The dotted line at the wall's foot is 35 to 80 pixels long per side. It reads 42 to 51 levels, 37 to 48 on main and 76 to 93 on #191's branch.
- A hull's fold at (0.45, -0.65) and (0.5, -0.65) m against the 1 m grid lets 1.0% and 1.2% of the read's weight pass from outside, between the planes of two cells. The test holds less than 1% at 16 other offsets. #209 has the case.

## Mutants

48 mutants of the rule ran against `LightVolumeReadBlockTests`, `LightVolumeOpenAirTests` and `LightVolumeHandDownTests`: 46 killed, 2 survived. Both survivors give the same picture:

- A bin without area counts for the sheet. Its place is a division by 0, so its height fails the comparison. The check stays, because GLSL does not promise that result.
- A plane with a block of 0 does not end the search early. The search then ends with 0 too, only later.

An earlier run on the form with all 27 cells had 37 mutants and 2 survivors. One showed that no test held the check at the grid's border, and `AStripAtOneBorderOfAGridStaysSlenderBesideAPlateAtTheOppositeBorder` now does. The other showed that the two places need no clamp to their cells, so the clamp is gone.
