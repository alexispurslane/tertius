# compare.py <control frames> <main frames> <out txt>
# Luminance (Rec. 709 of the 8-bit sRGB values, as #74 measured "levels of 255").
import sys, numpy as np
from PIL import Image
c_dir, m_dir, out = sys.argv[1:4]
def lum(path):
    a = np.asarray(Image.open(path).convert("RGB"), dtype=np.float32)
    return a @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
# boxes, in 1920x1080 pixels: (x0, y0, x1, y1)
boxes = {"left wall": (0, 300, 450, 800), "right wall": (1470, 300, 1920, 800), "far end": (760, 100, 1160, 500)}
prev = {}
rows = []
for i in range(180):
    c = lum(f"{c_dir}/c-{i:03d}.png"); m = lum(f"{m_dir}/c-{i:03d}.png")
    d = np.abs(c - m)
    row = [i, float(d.mean()), float(np.percentile(d, 99.9)), float(d.max()), float((d > 3).mean())]
    for name, (x0, y0, x1, y1) in boxes.items():
        for tag, img in (("c", c), ("m", m)):
            v = float(img[y0:y1, x0:x1].mean())
            row.append(v - prev.get((name, tag), v)); prev[(name, tag)] = v
    for tag, img in (("c", c), ("m", m)):
        v = float(img.mean()); row.append(v - prev.get(("frame", tag), v)); prev[("frame", tag)] = v
    rows.append(row)
cols = ["frame", "mean|c-m|", "p99.9|c-m|", "max|c-m|", "share>3"] + [f"{n}:{t}step" for n in boxes for t in "cm"] + ["frame:cstep", "frame:mstep"]
with open(out, "w") as f:
    f.write("\t".join(cols) + "\n")
    for r in rows: f.write("\t".join(f"{x:.3f}" if isinstance(x, float) else str(x) for x in r) + "\n")
a = np.array(rows)
print("mean|c-m| over walk: mean %.3f, max %.3f at %d" % (a[:,1].mean(), a[:,1].max(), a[a[:,1].argmax(),0]))
print("p99.9|c-m|: median %.2f, max %.2f at %d" % (np.median(a[:,2]), a[:,2].max(), a[a[:,2].argmax(),0]))
print("share of pixels |c-m|>3: median %.4f, max %.4f at %d" % (np.median(a[:,4]), a[:,4].max(), a[a[:,4].argmax(),0]))
for k, name in enumerate(cols[5:], start=5):
    col = np.abs(a[1:, k]); j = col.argmax() + 1
    print("%-18s largest |step| %.2f at frame %d; frames with |step|>=3: %d" % (name, col.max(), j, int((col >= 3).sum())))
