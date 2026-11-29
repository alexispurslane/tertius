"""Pairs of the layer-rule trial's test pictures: main left, the layer rule right, with a caption, and the red excess
(R - G levels) of main, the fallback trial and the layer rule. Main's and the fallback's pictures come from the fallback
trial (captures/issue47/trial/pictures); main's renderer is unchanged since 4163e5a3b."""
import sys
import numpy as np
from PIL import Image, ImageDraw

old = "/Users/alexispurslane/.t3/worktrees/tertius/t3-b67add1f-0dc50d255c9044c2/captures/issue47/trial/pictures/"
new = "/Users/alexispurslane/.t3/worktrees/tertius/t3-b67add1f-0dc50d255c9044c2/captures/issue47/layer/pictures/"
cap = "LEFT main 4163e5a3b's volume shaders; RIGHT the layer rule 97997790c (worktree t3-b67add1f); no shuttle"


def excess(im):
    x = np.asarray(im, dtype=np.float64)
    ex = x[..., 0] - x[..., 1]
    return int((ex > 20).sum()), ex[ex > 5].sum() / 1000


for n in ["closed-box-gap0.5", "closed-box-gap1.6", "closed-box-gap1.6-far", "closed-box-gap1.6-far-up", "wall-wash"]:
    a = Image.open(old + n + "-main.png").convert("RGB")
    t = Image.open(old + n + "-trial.png").convert("RGB")
    b = Image.open(new + n + "-layer.png").convert("RGB")
    sa, st, sb = excess(a), excess(t), excess(b)
    W, H = a.size
    out = Image.new("RGB", (2 * W + 8, H + 40), (255, 255, 255))
    out.paste(a, (0, 40))
    out.paste(b, (W + 8, 40))
    dr = ImageDraw.Draw(out)
    dr.text((6, 4), f"{n}: MAIN (left) and LAYER RULE (right). {cap}", fill=(0, 0, 0))
    dr.text((6, 20), f"red excess R-G, pixels over 20 / sum over 5 (k): main {sa[0]} / {sa[1]:.1f}k, layer {sb[0]} / {sb[1]:.1f}k "
            f"(opaque walls {st[0]} / {st[1]:.1f}k)", fill=(0, 0, 0))
    out.save(new + n + "-pair.jpg", quality=88)
    print(f"{n}: red excess pixels > 20 / sum > 5: main {sa[0]} / {sa[1]:.1f}k; opaque {st[0]} / {st[1]:.1f}k; layer {sb[0]} / {sb[1]:.1f}k")
