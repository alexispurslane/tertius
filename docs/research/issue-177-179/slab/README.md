# The read's slab (#177, #179): pictures, clip and timing

Main `4efb3b2e1` is on the left, the branch `issue-177-179-plane-slabs` (slab depth 1/16 cell) on the right. Each
scene uses main's settled exposure.

- `roof-crop.png`: the cabin still's roof beams (still x 840 to 1120, y 0 to 300), the frame over the blind weight map
  (white = blind), at 2x.
- `seat-crop.png`: the seat still at the seated person (x 1040 to 1280, y 520 to 720), the same way.
- `walk-163-shadow-gain4.png`: the walking person's shadow at frame 163, at 1x (top) and 4x gain (bottom).
- `walk-163-blind.png`: the same crop with its blind weight map.
- `walk-sbs.mp4`: the corridor walk, 60 fps, game speed.
- `report-*.txt`: tools/ab-timing reports, 5 interleaved rounds, 1920 x 1080 at 2/3 render scale, aleph's RX 9060 XT.
- `measure.py`, `sheet.py`, `gain4.py`, `maps.sh`, `delta.sh`, `guards.sh`, `clip.sh`: the tools.

## Later evidence (2026-12-09)

- `walk-163-volume-light.png`: the volume's diffuse light alone at walk frame 163, main on the left, the branch on the right.
- `roof-streak-main.png`, `roof-streak-branch.png`: the blind weight map at the top of the roof beam, zoomed, with map pixel coordinates.
