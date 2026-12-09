# Tool code (#189): reads the transmissions that each pixel reads on main (TERTIUS_FAR_READOUT=open): the diffuse d.a in
# red, the glossy g.a in green, the box flag in blue. Writes a sheet (still, d.a, g.a) and prints their statistics
# over the pixels inside the box.  open.py <takes> <out> scene...
import sys, numpy as np
from PIL import Image
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from readout import decode
takes, out = sys.argv[1], sys.argv[2]
for scene in sys.argv[3:]:
    v = decode(f'{takes}/{scene}-open.png')
    inside = v[..., 2] > 0.5
    scale = np.median(v[..., 2][inside]) if inside.any() else 1.0
    da, ga = v[..., 0] / scale, v[..., 1] / scale
    for name, t in (('d.a', da), ('g.a', ga)):
        ti = t[inside]
        print(f'{scene:11s} {name}: box share {inside.mean():.3f} scale {scale:.3f} mean {ti.mean():.4f} '
              f'p99 {np.percentile(ti, 99):.4f} max {ti.max():.3f} share>0.01 {(ti > 0.01).mean():.3f} '
              f'share>0.1 {(ti > 0.1).mean():.3f}')
    still = Image.open(f'{takes}/{scene}-A.png').convert('RGB')
    w, h = still.size
    sheet = Image.new('RGB', (w * 3 // 2, h // 2))
    sheet.paste(still.resize((w // 2, h // 2)), (0, 0))
    for i, t in enumerate((da, ga)):
        img = np.clip(np.sqrt(np.clip(t, 0, 1)) * 255, 0, 255).astype(np.uint8)
        sheet.paste(Image.fromarray(img).convert('RGB').resize((w // 2, h // 2)), ((i + 1) * w // 2, 0))
    sheet.save(f'{out}/open-{scene}.jpg', quality=85)
