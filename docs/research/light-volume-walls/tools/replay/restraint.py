import sys
sys.path.insert(0, "tools")
import replay
from replay import *
from strippixel import pixel
for cam in ("0.20", "0.05"):
    out = []
    for ch in (0, 1):
        replay.CHANNEL[0] = ch
        v = Volume(f"restraint-{cam}", sys.argv[1].split("/")[1]); R = Rules(v, sys.argv[1].split("/")[0]); R.sweep(2); R.sweep(1)
        out.append(pixel(R, v, np.array([float(cam), 0, -2.96])))
        if ch == 0:
            corner, w = v.grid(1); c = np.floor((np.array([2.25, -0.75, -1.1]) - corner) / w).astype(int)
            for P in v.plates(1, c):
                print(f"  camera {cam}: 0.5 m cell {tuple(c)} side {P.k % 6}: point {P.p.round(3)} area {P.area.round(3)} ext {P.ext.round(3)} cover {P.cover:.2f} red/area {v.light(P.k):.3f}")
    print(f"camera {cam} ({'alone' if cam == '0.20' else 'shared'}): pixel red {out[0]:.5g} green {out[1]:.5g} tint {out[0] - out[1]:.5g}", flush=True)
