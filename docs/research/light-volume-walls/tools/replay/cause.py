"""Where the red slab's light differs between the restraint test's two scenes: the light that its cell faces send
(outgoing tint per area times area, per bucket) and the receiver's read."""
import sys
sys.path.insert(0, "tools")
import replay
from replay import *
from strippixel import pixel
def tint(v, k):
    replay.CHANNEL[0] = 0; r = v.light(k); replay.CHANNEL[0] = 1; g = v.light(k); replay.CHANNEL[0] = 0
    return r, g
for name, label in (("restraint-0.20", "alone"), ("restraint-0.05", "shared")):
    v = Volume(name, "r1b")
    print(f"== {label} ({name})")
    for l in (0, 1):
        corner, w = v.grid(l); total = 0.0
        for i in range(side_of(l) ** 3):
            c = np.array(coords(l, i)); lo = corner + c * w; hi = lo + w
            if not (hi[0] > 1.95 and lo[0] < 2.55 and hi[1] > -1.55 and lo[1] < -0.45 and hi[2] > -1.15 and lo[2] < -1.05): continue
            for side in range(6):
                k = bucket(l, c, side); an = v.area_normal(k)
                if an[3] <= 0: continue
                r, g = tint(v, k); area = np.array(an[:3], float) / 4096 * w * w
                P = v.bucket_plate(l, c, side)
                pw = (r - g) * np.linalg.norm(area)
                if side == 5: total += pw
                print(f"  level {l} cell {tuple(int(x) for x in c)} side {side}: area {np.round(area, 4)} m², point {np.round(v.world(l, c, P.p), 3) if P else None}, red {r:.4f} green {g:.4f}, tint power {pw:.5f}")
        print(f"  level {l}: tint power of the -z faces: {total:.5f}")
