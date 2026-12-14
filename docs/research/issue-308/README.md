# Issue #308: the junction's dark, beaded line

Contact occlusion drew a dark, beaded line along the orbit cabin's wall-floor junction, where the path trace draws a
clean edge. PR #330 fixed it. Contact occlusion now takes away only the light that the screen probes could not see
blocked, and a blocker gives back its albedo times the light that it blocks. ARCHITECTURE.md, "Contact occlusion",
describes the model. This record keeps the gate's pictures and the scripts that measured them.

All measurements are on aleph (RX 9060 XT, RADV). The pictures come from head f222216b8, before the review's fixes. The
final head 97810a61e changed the boarding film by 0.047 levels on average against them.

## Pictures

| File | What it shows |
|---|---|
| `pictures/orbit-junction-zoom.png` | Orbit frame 239 at 4× zoom: main, the fix, contact occlusion off, and the CPU path trace |
| `pictures/orbit-main-left-fix-right.mp4` | The orbit film, main on the left and the fix on the right, at game speed |
| `pictures/board-21-boots.png` | Boarding frame 21 at the boots: main, the fix, and the fix minus main ×8 |
| `pictures/board-21-diff.png` | Boarding frame 21, full size, the fix minus main ×8: the closed corner, the jambs' feet, the boots, the struts |
| `pictures/board-179-diff.png` | Boarding frame 179, full size, the fix minus main ×8: the stairs' foot, the wall junction, the boots |
| `pictures/deck-60-diff.png` | Deck frame 60, full size, the fix minus main ×8: the boxes' corners |

In each difference image, mid gray is no change, and brighter means that the fix is lighter.

## Results on the final head

| Measure | main | fix | contact occlusion off | bar |
|---|---|---|---|---|
| Orbit frame 239, junction line depth (levels) | 28.0 | 6.1 | 0.8 | at most 4.8, accepted miss |
| Orbit frame 239, variation along the edge | 1.98 | 0.91 | 0.85 | at most 0.85, accepted miss |
| Lamp-lit white box foot, engine over path trace | 0.379 | 0.553 | 0.553 | no farther than main |
| Red wall foot (R, G, B), engine over path trace | 0.53, 0.58, 0.58 | 0.94, 0.71, 0.69 | 1.02, 1.11, 1.12 | tint like the trace |
| Ceiling boil against the running mean, 7 windows | 0.435 | 0.438 | | no higher (standard error 0.007) |
| Deck frame span, 6 interleaved runs | | −0.009 ms | | at most +0.02 ms |
| Floor ring luma around the boarding film's right boot, frame 21 | 46 | 50 | | boots keep a contact shadow |

The two misses have one cause: the probes' kept share counts only blockers within 0.25 m of the probe's pixel. Issue
#332 gives the probes a horizon search of their own.

## Scripts

| File | Use |
|---|---|
| `scripts/orbit-l01.json` | The orbit take: `--script orbit-l01.json --in-flight 1 --exposure -3.6356225`. Frame 239 of level-01 is video frame 259 |
| `scripts/depth.py <png> <y0> <y1> [x0 x1]` | The line depth: for each column, the darkest luma between rows y0 and y1 below the mean of the rows 6 to 10 pixels away. The orbit gate used rows 440 to 500 |
| `scripts/beads.py <dir> <trace png>` | The luma at the junction line, its dip, and its variation from pixel to pixel along the edge |
| `scripts/profile.py <dir> <trace png>` | The mean luma across the junction by row, averaged along the edge |
| `scripts/diffimg.py <main.mkv> <fix.mkv> <frame> <out> <gain>` | One frame of each film, and the fix minus main amplified around mid gray |
| `scripts/cmp308.py <scene> <spp>` | The path trace's diffuse light beside the engine's, by distance from the blocker's face. It reads the dump of `Research308Tests` and runs the CPU path tracer `pt` in `img` mode |
| `scripts/research308-harness.patch` | The research harness, on main c62b19407: `Research308Tests` (the lamp box and the red junction scenes), the scene dump and the readbacks. Apply it in a research worktree with hooks off |

The film takes used the published demo with `--headless --video <file>.mkv --fps 60`. The boarding take is
`docs/research/issue-237/boarding.json --exposure -5.043`, the deck `scripts/temporal-upscale-timing.json --size
1920x1080 --exposure -0.04`, and the ceiling `docs/research/issue-243/scripts/rect-lamps-long.json --exposure
-2.389354`. The boil is `docs/research/issue-243/scripts/boil_windows.py` on the crop 1200:300:360:0. The film
differences are `docs/research/issue-282/scripts/mkvdiff.py`.

The `pt` binary was a scratch build with an `img` mode, related to the tracer in `docs/research/issue-208/tools/pt.cpp`
on the branch `issue-208-volume-lost-light`. This record could not tie the binary to one commit of that source.
