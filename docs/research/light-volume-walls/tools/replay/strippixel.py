"""ANeutralNeighbour's measure as the pixel reads it: the +z lobes of the 8 cells of the 0.5 m grid around the receiver's
center point moved 0.45 cell along its normal, blended by trilinear weights on the cells' centers (volume_receive.glsl)."""
import sys
sys.path.insert(0, "tools")
from replay import *
def pixel(R, v, world):
    corner, w = v.grid(1); q = (world - corner) / w + np.array([0, 0, 0.45]); local = q - 0.5
    base = np.floor(local).astype(int); f = local - base; total = 0.0
    for cz in (0, 1):
        for cy in (0, 1):
            for cx in (0, 1):
                wt = (f[0] if cx else 1 - f[0]) * (f[1] if cy else 1 - f[1]) * (f[2] if cz else 1 - f[2])
                if wt > 0: total += wt * R.lobe(1, base + np.array([cx, cy, cz]), 4)
    return total
if __name__ == "__main__":
  for rule, ext in [tuple(x.split("/")) for x in sys.argv[1].split(",")]:
      vals = []
      for name in ("strips1", "strips2"):
          v = Volume(name, ext); R = Rules(v, rule); R.sweep(2); R.sweep(1)
          vals.append(pixel(R, v, np.array([0, 0, -2.96])))
      print(f"strips {rule}/{ext}: pixel blend alone {vals[0]:.4g}, with white {vals[1]:.4g}, ratio {vals[1] / vals[0]:.3f}", flush=True)
