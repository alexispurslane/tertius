import sys
sys.path.insert(0, "tools")
import replay
from replay import *
from strippixel import pixel
rule, ext = sys.argv[1].split("/")
for scene, num, den, what in (("restraint", "0.05", "0.20", "red slab shared / alone"), ("crossing", "0.20", "0.05", "reflector across / outside")):
    t = {}
    for cam in (num, den):
        vals = {}
        for ch in (0, 1):
            replay.CHANNEL[0] = ch
            v = Volume(f"{scene}-{cam}", ext); R = Rules(v, rule); R.sweep(2); R.sweep(1)
            for x in (0.05, 0.125, 0.2):
                vals.setdefault(x, []).append(pixel(R, v, np.array([x, 0, -2.96])))
        t[cam] = {x: a - b for x, (a, b) in vals.items()}
    print(f"{rule}: {what}: " + ", ".join(f"x {x}: {t[num][x] / t[den][x]:.4f}" for x in (0.05, 0.125, 0.2)) + f"  (tints {num}: {[round(t[num][x], 6) for x in (0.05, 0.125, 0.2)]}, {den}: {[round(t[den][x], 6) for x in (0.05, 0.125, 0.2)]})", flush=True)
