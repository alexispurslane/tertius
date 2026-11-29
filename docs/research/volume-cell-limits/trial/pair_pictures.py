"""Pairs of the trial's test pictures: main left, trial right, with a caption, and the red excess (R - G levels) of each."""
import sys, numpy as np
from PIL import Image, ImageDraw
d = "/Users/alexispurslane/.t3/worktrees/tertius/t3-b67add1f-0dc50d255c9044c2/captures/issue47/trial/pictures/"
cap = "tree t3-b67add1f, commit 2619205e1; left: volume_source.comp of main 4163e5a3b; right: the trial"
for n in ["closed-box-gap0.5", "closed-box-gap1.6", "closed-box-gap1.6-far", "closed-box-gap1.6-far-up", "wall-wash"]:
    a = Image.open(d + n + "-main.png").convert("RGB"); b = Image.open(d + n + "-trial.png").convert("RGB")
    stats = []
    for im in (a, b):
        x = np.asarray(im, dtype=np.float64); ex = x[..., 0] - x[..., 1]
        stats.append((int((ex > 20).sum()), ex[ex > 5].sum() / 1000))
    W, H = a.size; out = Image.new("RGB", (2 * W + 8, H + 40), (255, 255, 255))
    out.paste(a, (0, 40)); out.paste(b, (W + 8, 40)); dr = ImageDraw.Draw(out)
    dr.text((6, 4), f"{n}: MAIN (left) and TRIAL (right). {cap}", fill=(0, 0, 0))
    dr.text((6, 20), f"red excess R-G: pixels over 20 / sum over 5 (k): main {stats[0][0]} / {stats[0][1]:.1f}k, trial {stats[1][0]} / {stats[1][1]:.1f}k", fill=(0, 0, 0))
    out.save(d + n + "-pair.jpg", quality=88)
    print(f"{n}: red excess pixels > 20 / sum > 5: main {stats[0][0]} / {stats[0][1]:.1f}k; trial {stats[1][0]} / {stats[1][1]:.1f}k")
