"""The restraint test's 'alone' scene with the red slab's thin faces removed from the 0.5 m grid (area set to 0), read at
x 0.125, against the 'shared' scene."""
import sys
sys.path.insert(0, "tools")
import replay
from replay import *
from strippixel import pixel
P = np.array([0.125, 0, -2.96])
def read(name, rule, drop):
    vals = []
    for ch in (0, 1):
        replay.CHANNEL[0] = ch
        v = Volume(name, "r1b"); v.W = v.W.copy(); v.F = v.W.view(np.float32)
        for (c, side) in drop:
            k = bucket(1, np.array(c), side); v.W[v.SURF + 16 * k: v.SURF + 16 * k + 4] = 0
        R = Rules(v, rule); R.sweep(2); R.sweep(1); vals.append(pixel(R, v, P))
    return vals[0] - vals[1]
cells = [(12, 5, 5), (12, 6, 5)]
cases = {
    "as captured": [],
    "without the +y top face": [((12, 6, 5), 2)],
    "without the ±x and -y faces": [(c, s) for c in cells for s in (0, 1, 3)],
    "without every thin face": [(c, s) for c in cells for s in (0, 1, 2, 3)],
}
for rule in sys.argv[1:]:
    shared = read("restraint-0.05", rule, [])
    for label, drop in cases.items():
        alone = read("restraint-0.20", rule, drop)
        print(f"{rule}: alone {label}: tint {alone:.6f}; shared {shared:.6f}; shared / alone {shared / alone:.4f}", flush=True)
