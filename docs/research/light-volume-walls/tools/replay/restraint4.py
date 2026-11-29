import sys
sys.path.insert(0, "tools")
import replay
from replay import *
from strippixel import pixel
rule, ext = sys.argv[1].split("/")
for cam in ("0.20", "0.05"):
    res = {}
    for ch in (0, 1):
        replay.CHANNEL[0] = ch
        v = Volume(f"restraint-{cam}", ext); R = Rules(v, rule); R.sweep(2); R.sweep(1)
        for x in (0.05, 0.125, 0.2):
            res.setdefault(x, []).append(pixel(R, v, np.array([x, 0, -2.96])))
        corner, w = v.grid(1)
        res.setdefault("cells", []).append([R.lobe(1, np.floor((np.array([x, 0, -2.96]) - corner) / w).astype(int), 4) for x in (-0.25, 0.25)])
    print(f"{rule}: scene of camera {cam} ({'alone' if cam == '0.20' else 'shared'}): tint read at x 0.05 {res[0.05][0] - res[0.05][1]:.5g}, at x 0.2 {res[0.2][0] - res[0.2][1]:.5g}; red lobes of cells x 7 / 8: {res['cells'][0][0]:.5g} / {res['cells'][0][1]:.5g}", flush=True)
    if cam == "0.20": A = res
    else:
        for x in (0.05, 0.125, 0.2):
            print(f"  {rule}: same point x {x}: shared / alone {(res[x][0]-res[x][1]) / (A[x][0]-A[x][1]):.4f}")
