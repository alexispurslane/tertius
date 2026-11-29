"""Research tool code of #47's layer-rule videos: the camera's position in its frame at each dump of a probe, and the
ticks where a grid of the light volume snaps. A grid of cell width w has its corner at IEEERemainder(-p, w) (the anchor,
LightVolumePass.Record), so it snaps when the camera's position p in its frame crosses (k + 0.5) w on an axis.
usage: snaps.py <probe folder> <camera id>"""
import glob
import json
import math
import sys

folder, camera = sys.argv[1], sys.argv[2]
rows = []
for path in sorted(glob.glob(f"{folder}/p*.json")):
    d = json.load(open(path))
    cam = [e for e in d["entities"] if e["id"] == camera]
    if cam and d.get("camera") == camera:
        rows.append((d["tick"], cam[0]["pose"]["frame"], cam[0]["pose"]["position"]))
print(f"{len(rows)} dumps; frames {sorted({r[1] for r in rows})}; ticks {rows[0][0]} to {rows[-1][0]}")
for t, _, p in rows[:: max(1, len(rows) // 12)]:
    print(f"  tick {t}: position {[round(v, 3) for v in p]}")
for w in (0.25, 0.5, 1.0, 2.0):
    snaps = []
    for (t0, f0, p0), (t1, f1, p1) in zip(rows, rows[1:]):
        for a in range(3):
            if math.floor(p0[a] / w + 0.5) != math.floor(p1[a] / w + 0.5):
                snaps.append((t0, t1, "xyz"[a]))
    print(f"grid {w} m: {len(snaps)} snaps: {snaps[:12]}")
