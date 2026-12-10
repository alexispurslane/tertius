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

The pictures compare with 45885abdc, so that they show this change alone. #191's branch then moved to c2fd558e8, with steadier lines at the grids' borders and a wider fade to the map. On the merge of the two (fbe304349), both faults stay gone (`merged-head.png`: main, c2fd558e8, the merge).

| | c2fd558e8 | The merge |
|---|---|---|
| Mean of the slit's 85 pixels over 215 levels on 45885abdc | 241.9 | 96.5 |
| Frame, deck | 7.007 ms | 6.999 ms |
| Frame, cabin | 8.096 ms | 8.162 ms |
| Frame, crowd | 7.053 ms | 7.111 ms |

The final rule, with the wall's condition of "A walking person" below, was timed in a run of its own against both, medians of 5 runs. Every frame time here leaves out the pass that captures the screenshot:

| Scene | c2fd558e8 | First form (32a128b8a) | Final rule | Final rule against c2fd558e8 |
|---|---|---|---|---|
| Deck | 7.007 ms | 6.970 ms | 6.968 ms | -0.039 ms, the runs overlap |
| Cabin | 8.064 ms | 8.141 ms | 8.169 ms | +0.105 ms |
| Crowd | 7.051 ms | 7.106 ms | 7.114 ms | +0.064 ms |

The planes pass takes the same time in both forms (0.055, 0.096 and 0.092 ms in the final rule). The runs of the two forms overlap in every scene.

The Rendering suite passes on fbe304349: in Checked 4659 of 4677 tests pass and 18 are skipped, and in Release 4658 of 4676 pass and 18 are skipped.

On the same merge, the read's blind weight equals the one before it: every count and every step of the table above is the same for c2fd558e8 as for 45885abdc, and the same for the merge as for the fix.

The pictures of the walk were taken before the wall's condition changed ("A walking person"). The change moves at most 17 pixels by over 16 levels in any frame of the walk. The film shows the final rule on f2ba73132 at the right and #191's branch at 2ece96b64 at the left.

## A walking person

A plane of a person's arm or leg can change between slender, body and wall from frame to frame. Stills cannot show that. So a camera stands still in the cabin for 240 frames while a person walks up to it, through the seat and stops in front of it. The exposure is held at 0.18621826 stops. The crowd of `rigs-crowd` walks for 120 frames at -9.221908 stops.

The first form of the wall's condition asked only that the sheet touches every column. That gave a one-frame flash on the seat at frame 140, and from frame 141 a dark shard beside the shoulder that stayed. The shoulder touches every column of its 0.25 m cell but covers only 7 of 16 centers, and its plane stands in the open air beside it. A wall now covers every center, and both are gone.

![The seat behind the walker: #191's branch, the first form and the final rule](walker-shard.png)

At frames 100 to 170, nine frames were compared with lines traced through the meshes. The shard's box is x 680 to 830, y 480 to 560 of the 1280 x 720 frame, at frame 144.

| | c2fd558e8 | First form (32a128b8a) | Final rule |
|---|---|---|---|
| Pixels of the shard's box under half of the traced light | 37 | 475 | 50 |
| Blind pixels, mean of the nine frames | 1665 | 976 | 803 |
| Hard steps, mean of the nine frames | 753 | 512 | 459 |

To see the class changes alone, each frame was replayed twice: as it is, and with each plane's block held at its value of the frame before. The table counts the reads of 6.0 million (walker) and 3.2 million (crowd) that differ between the two.

| | c2fd558e8 | First form | Final rule |
|---|---|---|---|
| Walker: planes per frame whose block changes by 0.4 or more | 1.2 | 16.1 | 15.5 |
| Walker: reads whose light differs by over 25%, over 50% | 2244, 759 | 2424, 879 | 2181, 643 |
| Walker: reads whose blind weight differs by over 0.5 | 122 | 175 | 123 |
| Crowd: reads whose light differs by over 25%, over 50% | 209, 23 | 230, 13 | 230, 13 |
| Crowd: reads whose blind weight differs by over 0.5 | 19 | 2 | 2 |

The next table follows fixed places of the still surfaces, in the frames where the camera sees them. A light step is over the place's median light on c2fd558e8.

| Walker | c2fd558e8 | First form | Final rule |
|---|---|---|---|
| Largest light step of all frames | 5.99 | 4.80 | 4.80 |
| Largest light step per frame, mean of the frames | 0.526 | 0.524 | 0.509 |
| Light steps over 50% | 16310 | 18412 | 18196 |
| Largest blind step per frame, mean of the frames | 0.149 | 0.104 | 0.087 |
| Blind steps over 0.5 | 229 | 237 | 87 |

Light steps over 50% are 12% more frequent. Half of the added steps over 25% lie on a dark wall behind the person, which gets more light than before, so its steps are larger against the old median. The film does not show them. In blocks of 8 x 8 pixels, the walker's film has a mean step of 0.980 levels per frame, against 0.982 on c2fd558e8. A block's blink is half of its second difference over time. 282 blocks blink by over 4 levels more than on c2fd558e8, and 1165 by over 4 levels less. With the first form it was 1063 more and 1571 less. In the crowd no block blinks by over 2 levels more.

## With #191's movers' bundle

#191's branch then changed how moving bodies light the volume (2ece96b64). It keeps the masks of moving surfaces in words of their own. The sheet read the word that then holds the surfaces at rest alone, so after a plain merge a body changed its block by moving: 5779 planes of the test's room did. The sheet now joins both words (`binMasks`), and `ABodyThatMovesBlocksTheReadAsItDoesAtRest` holds it. Every measurement ran again, 2ece96b64 against the merge f2ba73132, with new traced lines.

| | 2ece96b64 | f2ba73132 |
|---|---|---|
| Blind pixels at walk 18, 28, 33, 110 and the cabin | 6684, 10506, 11622, 1944, 3537 | 1110, 3435, 4149, 387, 1625 |
| Hard steps, same order | 1246, 1944, 1835, 716, 960 | 675, 975, 1115, 212, 622 |
| Cabin posts: blind pixels, largest step | 631, 0.94 | 0, 0.00 |
| Walk 110 posts: blind pixels, largest step | 790, 0.94 | 73, 0.46 |
| Mean of the slit's 85 pixels, levels | 241.9 | 96.6 |
| Walker: pixels of the shard's box under half of the traced light, frame 144 | 11 | 7 |
| Walker: blind pixels, hard steps, mean of nine frames | 1627, 731 | 772, 438 |
| Walker: planes per frame whose block changes by 0.4 or more | 1.2 | 15.5 |
| Walker: reads that these changes alone move by over 25%, over 50% of their light | 1485, 467 | 1343, 367 |
| Walker: the same, by over 0.5 of blind weight | 148 | 128 |
| Walker: largest light step of all frames | 1.25 | 1.16 |
| Walker: largest light step per frame, mean of the frames | 0.226 | 0.195 |
| Walker: light steps over 25%, over 50% | 2927, 344 | 3011, 268 |
| Walker: largest blind step per frame, mean of the frames | 0.151 | 0.085 |
| Walker: blind steps over 0.5 | 192 | 68 |
| Crowd: reads that the changes alone move by over 25%, over 50% of their light | 71, 15 | 28, 4 |

In the walker's film, 136 blocks blink by over 4 levels more than on 2ece96b64, and 249 by over 4 levels less. In the crowd no block blinks by over 2 levels more. The orbit cabin and the closed hallway are the same to the pixel, and the deck differs by 1 level in one frame. In the cockpit, the mean error against the traced lines falls from 0.089 to 0.055 stops.

| Scene | 2ece96b64 | f2ba73132 | Difference | Planes pass |
|---|---|---|---|---|
| Deck | 7.017 ms | 7.037 ms | +0.019 ms, the runs overlap | 0.026 to 0.063 ms |
| Cabin | 8.249 ms | 8.322 ms | +0.074 ms, the runs overlap | 0.046 to 0.111 ms |
| Crowd | 7.165 ms | 7.235 ms | +0.070 ms | 0.043 to 0.114 ms |

A first timed run of the cabin gave 11.6 to 12.0 ms in 7 of its 10 runs, on both heads, and 8.3 ms in the others. The cause is not known. The table has the second run.

The Rendering suite passes on f2ba73132: in Checked 4684 of 4702 tests pass and 18 are skipped, and in Release 4683 of 4701 pass and 18 are skipped.

## On main with #191

Main merged #191 at 09540dd00, with three changes after 2ece96b64: a loose thing is a mover while it lies still (`RenderFlags.CanMove`), the far store refills after a camera cut, and corrected text. The merge f8d36f448 changes no line of the rule. Every measurement below ran again, main 09540dd00 against the merge, with new traced lines.

`wall-foot-30.png` shows the foot of the walk's right wall at frame 30, main left and the merge right. The white line on main is gone.

![The foot of the walk's right wall at frame 30: main, the merge](wall-foot-30.png)

| | 09540dd00 | f8d36f448 |
|---|---|---|
| Mean of the slit's 85 pixels at frame 18, levels (target 96.3) | 242.0 | 95.5 |
| Mean of the line's 122 pixels at frame 30, levels | 239.7 | 92.4 |
| Blind pixels at walk 18, 28, 33, 110 and the cabin | 6689, 10511, 11628, 1944, 3537 | 1110, 3435, 4149, 387, 1625 |
| Hard steps, same order | 1243, 1944, 1833, 716, 960 | 675, 975, 1115, 212, 622 |
| Cabin posts: blind pixels, largest step | 631, 0.94 | 0, 0.00 |
| Walk 110 posts: blind pixels, largest step | 790, 0.94 | 73, 0.46 |
| Pixels under half of the traced light at walk 18, 28, 33, 110 and the cabin | 5373, 9191, 10188, 6269, 2971 | 1045, 3099, 3817, 747, 1595 |

The merge's blind pixels and post steps equal those of f2ba73132. Of the pixels under half of the traced light, 57, 5, 5, 0 and 8 are new and also read under half of main's light. In the walk, every 40-pixel tile below 200 levels that the merge darkens by more than 11 levels lies at the slit or its glow, at x 1120 to 1279 and y 520 to 679.

Main's own changes move the walk's light: up to 1.5 levels of mean change per frame against 2ece96b64. So the merge's effect on main was compared with the fix's effect on 2ece96b64, pixel by pixel. In no frame of the walk do more than 47 pixels differ by over 16 levels, and in the cabin none. Main's cabin differs from 2ece96b64's by 0.004 levels on the mean, after the first frame.

The exit cabin's GPU frame on aleph at 2/3 render scale, medians of 5 interleaved runs: 8.285 ms on main and 8.349 ms on the merge, +0.064 ms, all of it in the planes pass (0.048 to 0.111 ms). The runs overlap. One run of main took 10.42 ms. In a first timed run, 3 of 10 runs took 12.6 to 13.9 ms, on both trees, with every pass slower. A sampler of each process's GPU time saw no other process on the GPU, but it sampled once per second and missed some stretches.

The suites ran on f8d36f448 in Checked, then in Release. All tests of the nine projects pass but the four Host tests of #139. Rendering passes 4699 of 4717 in Checked and 4698 of 4716 in Release, with 18 skipped in each.

## The rules that did not work

1. The plane carried straight on. The first rule took the columns whose third of their cell lies within a third of a cell of the plane, carried on past the cell. The hull folds by 80° just above cell (11, 9, 5), so the carried plane missed its other side by about 2 cm. The hull's lip counted as slender and blocked 1/5 of the lines to a light of 88. `first-rule-slit.png` shows frames 28 and 33: #191's branch, the first rule, the final rule. A comparison of tile means over the walk missed this slit. The comparison of each tile over time found it.
2. A slender part that blocks by its measured area. A grid that captures a surface counts a whole column where the surface covers the column's center. A post 5 cm wide over a center then measures as a full column, and the lobe comes back.
3. Two neighboring centers as a wide part in every bin. A restricted bin sets a center for two of the finer grid's four centers, so a post at (0.1, 0.06) m counted as wide, and the seen part stepped by 0.116 between places. The bin's area now has to fill its center columns by 3/4, and the step is 0.033.
4. A wall that only touches every column ("A walking person", above).

`SheetSlack` is the most that two planes of one sheet differ in height halfway between their places, in cells. The sweep takes a build of the final rule with each value, and each build's own planes and light. A new leak is a pixel that reads over 4 times the frame's median light more than the traced lines give and than c2fd558e8 read.

| `SheetSlack` | Blind pixels at walk 18, 28, 33, 110 and the cabin | New leaks, same order |
|---|---|---|
| 1/6 | 1123, 3324, 3965, 312, 1513 | 6, 119, 135, 53, 25 |
| 1/4 | 1134, 3350, 4028, 316, 1625 | 6, 119, 135, 53, 25 |
| 1/3 | 1134, 3443, 4143, 387, 1625 | 6, 119, 135, 6, 25 |
| 1/2 | 2219, 4991, 5764, 400, 1771 | 8, 119, 137, 6, 25 |

The 119 and 135 new leaks at frames 28 and 33 are the sunlit surface of "What is left". An earlier sweep chose the same value. It replayed the rule on the CPU from the 6 planes that a cell keeps, while the shader reads all 18 bins, so its counts differed from the tables above.

## What is left

- 25 pixels at the top edge of the cabin still read 2.0 to 2.2, where the traced lines give 0.1 to 0.2 and #191's branch gave 0.4 to 0.8. Most lie on near-black paint.
- At frames 28 and 33, 119 and 135 pixels of a sunlit surface read about 4% brighter than on #191's branch.
- A few hundred pixels per walk frame read ordinary room light where the traced lines are closed.
- The dotted line at the wall's foot is 35 to 80 pixels long per side. It reads 42 to 51 levels, 37 to 48 on main and 76 to 93 on #191's branch. One bin of the 1 m grid holds the wall's inner panel and the hull's foot face behind it, and their one averaged plane stands in front of the hull's pixels (slot 1 of cell (12, 6, 5) on the right, of (5, 6, 5) on the left). With that plane open, the light comes back. #212 has the case and `dotted-line.png` the crops.
- In the gap beside the cockpit's right window, 36 pixels read 0.30 and the traced lines give 0.0004. #191's branch reads the same. The hull folds in cell (10, 7, 1) of the 1 m grid and leaves 6 of its 16 column centers open, so its two planes block 2/3 each. `window-gap.png` shows the place, and #215 has the case.
- In the exit cabin, a bright line lies at the foot of the left wall: 108 pixels of the picture, 26 of the frame at its render scale. They read up to 1.4 in the frame's light, while the volume's read gives 0.01 to 0.2 there. They lie 5.7 to 6.7 m from the camera, where the volume's share fades and the map at the eye lights the rest ("THE MAP'S FADE", #191). The light that the read does not give, over the fade's share, is 1.5 to 1.8 on one hull face and 3.7 to 3.9 on the other. So the line comes from the map at the eye, not from the read, and the merge moves its mean from 99.3 to 99.0 levels. It belongs to #197, a far pixel lit from its own place. Main before #191 shows a fainter line at the same place.
- The end face of a recess, narrower than a column, counts as slender, and light from outside a hull can pass it. #213 has the case. The Blue Danube has 16 such faces, none at the cabin.
- A hull's fold at (0.45, -0.65) and (0.5, -0.65) m against the 1 m grid lets 1.0% and 1.2% of the read's weight pass from outside, between the planes of two cells. The test holds less than 1% at 16 other offsets. #209 has the case.

## Mutants

48 mutants of the rule ran against `LightVolumeReadBlockTests`, `LightVolumeOpenAirTests` and `LightVolumeHandDownTests`: 46 killed, 2 survived. Both survivors give the same picture:

- A bin without area counts for the sheet. Its place is a division by 0, so its height fails the comparison. The check stays, because GLSL does not promise that result.
- A plane with a block of 0 does not end the search early. The search then ends with 0 too, only later.

9 more mutants ran on f2ba73132, 4 of the wall's condition and 5 of the joined masks. All 9 are killed.

An earlier run on the form with all 27 cells had 37 mutants and 2 survivors. One showed that no test held the check at the grid's border, and `AStripAtOneBorderOfAGridStaysSlenderBesideAPlateAtTheOppositeBorder` now does. The other showed that the two places need no clamp to their cells, so the clamp is gone.
