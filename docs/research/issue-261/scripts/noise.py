import sys, numpy as np
from PIL import Image
S = sys.argv[1]
regions = {"window": {"whole": (0, 0, 1920, 1080), "aft end": (700, 380, 1060, 620), "glass": (0, 0, 520, 420)},
           "far": {"whole": (0, 0, 1920, 1080), "puff and fringe": (380, 160, 1120, 640)},
           "near": {"whole": (0, 0, 1920, 1080), "fringe": (1050, 380, 1250, 640)}}
for view, regs in regions.items():
    for tree in ("main", "branch"):
        frames = np.stack([np.asarray(Image.open(f"{S}/film-{tree}/{view}-{i:06d}.png").convert("L"), dtype=np.float32)
                           for i in range(0, 180)])
        dev = np.abs(frames - frames.mean(axis=0))
        out = [f"{view:6} {tree:6}"]
        for name, (x0, y0, x1, y1) in regs.items():
            d = dev[:, y0:y1, x0:x1]
            out.append(f"{name}: mean {d.mean():.3f} p99 {np.percentile(d, 99):.2f}")
        print(" | ".join(out))
