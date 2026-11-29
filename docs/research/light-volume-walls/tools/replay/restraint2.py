import sys
sys.path.insert(0, "tools")
import replay
from replay import *
from strippixel import pixel
rule, ext = sys.argv[1].split("/")
for cam, drop in (("0.20", False), ("0.20", True), ("0.05", False)):
    out = []
    for ch in (0, 1):
        replay.CHANNEL[0] = ch
        v = Volume(f"restraint-{cam}", ext)
        if drop:
            corner, w = v.grid(1); c = np.floor((np.array([2.25, -0.75, -1.1]) - corner) / w).astype(int)
            for dy in (-1, 0, 1):
                for side in (0, 1, 2, 3):
                    v.excluded.add(bucket(1, c + np.array([0, dy, 0]), side))
        R = Rules(v, rule); R.sweep(2); R.sweep(1); out.append(pixel(R, v, np.array([float(cam), 0, -2.96])))
    print(f"{rule}: camera {cam}{' without the side and top plates of the shared column' if drop else ''}: tint {out[0] - out[1]:.5g}", flush=True)
