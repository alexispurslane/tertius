"""Research tool code of #47: the region table of the constant stills (regions.txt), 8-bit sRGB red, 120-frame means of main,
the layer rule, the rule with WallFacesStayInClear = true and the opaque walls. Run in the worktree root, in the dev shell:
python3 -I captures/issue47/layer/constant/regions.py | tee captures/issue47/layer/constant/regions.txt"""
import glob
import numpy as np
from PIL import Image
def mean(folder, name):
    fs = sorted(glob.glob(f"{folder}/{name}-*.png"))
    return np.mean([np.asarray(Image.open(f).convert("RGB"), dtype=float) for f in fs], axis=0), len(fs)
L = "captures/issue47/layer"
sets = {
  "deck": ("unbelt", "captures/issue47/gain/deck-main", f"{L}/pairs/deck-layer", f"{L}/constant/deck-clear", "captures/issue47/trial/pairs/deck-trial",
           {"left hull wall, low": (30, 330, 200, 180), "dark right wall": (1060, 190, 200, 230), "lit right wall": (885, 230, 175, 190),
            "far ceiling over the door": (410, 40, 360, 120), "floor in front": (130, 540, 255, 165),
            "floor at the left wall's foot": (110, 520, 180, 50), "floor at the right wall's foot": (960, 490, 160, 60), "whole frame": (0, 0, 1280, 720)}),
  "old shuttle cockpit": ("cockpit", "captures/issue47/trial/pairs/old-main", f"{L}/pairs/old-layer", f"{L}/constant/old-clear", "captures/issue47/trial/pairs/old-trial",
           {"dark canopy": (1100, 150, 150, 100), "overhead panel": (770, 65, 120, 130), "left wall": (20, 350, 200, 150),
            "cabin floor": (700, 600, 200, 80), "console beside the display": (852, 515, 30, 25), "right wall": (980, 560, 70, 140), "whole frame": (0, 0, 1280, 720)}),
}
for scene, (name, m, l, c, o, regions) in sets.items():
    M, nm = mean(m, name); Lr, nl = mean(l, name); C, nc = mean(c, name); Op, no = mean(o, name)
    print(f"{scene}: frames main {nm}, rule {nl}, constant on {nc}, opaque {no}; 8-bit sRGB red, 120-frame means")
    print("| Region | main | rule − main | rule with the constant on − main | opaque walls − main |")
    print("|---|---|---|---|---|")
    for k, (x, y, w, h) in regions.items():
        r = lambda img: img[y:y + h, x:x + w, 0].mean()
        print(f"| {k} | {r(M):.1f} | {r(Lr) - r(M):+.1f} | {r(C) - r(M):+.1f} | {r(Op) - r(M):+.1f} |")
