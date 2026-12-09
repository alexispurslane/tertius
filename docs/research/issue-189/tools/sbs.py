# Tool code (#189): puts images side by side at half size: sbs.py out.jpg a.png b.png [...]
import sys
from PIL import Image
out, paths = sys.argv[1], sys.argv[2:]
ims = [Image.open(p).convert('RGB') for p in paths]
w, h = ims[0].size
s = Image.new('RGB', (w // 2 * len(ims), h // 2))
for i, im in enumerate(ims):
    s.paste(im.resize((w // 2, h // 2)), (i * (w // 2), 0))
s.save(out, quality=85)
