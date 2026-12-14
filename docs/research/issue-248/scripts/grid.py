# The demo's EarthGrid (DemoScenes.cs) at any size: deep blue with light lines 0.7 degrees wide every 10 degrees.
import sys, numpy as np
w = int(sys.argv[1]); h = w // 2
off = float(sys.argv[2]) if len(sys.argv) > 2 else 0
def on(deg): deg = deg + off; return np.abs(deg - 10 * np.round(deg / 10)) < 0.35
x = (np.arange(w) + .5) * 360 / w; y = (np.arange(h) + .5) * 180 / h
line = on(x)[None, :] | on(y)[:, None]
a = np.empty((h, w, 4), np.uint8)
a[...] = (35, 85, 170, 255); a[line] = (190, 210, 240, 255)
a.tofile(f"/tmp/claude-1000/r248/grid-{w}" + (f"-o{off:g}" if off else "") + ".rgba")
print(w, h, 'line share of texels %.4f' % line.mean())
