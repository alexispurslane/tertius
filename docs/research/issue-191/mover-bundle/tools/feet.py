# feet.py <out> <frames, such as 20,75> <name=film folder>...: the floor under the walker, one row per frame, one column per film
import sys
from PIL import Image, ImageDraw
films = [a.split('=') for a in sys.argv[3:]]
frames = [int(f) for f in sys.argv[2].split(',')]
crops = [[Image.open(f'{d}/cockpit-{f:06d}.png').convert('RGB') for _, d in films] for f in frames]
w, h = crops[0][0].size
box = (int(.33 * w), int(.60 * h), int(.67 * w), int(.97 * h))
cw, ch = box[2] - box[0], box[3] - box[1]
out = Image.new('RGB', (len(films) * cw, len(frames) * (ch + 18)))
for j, row in enumerate(crops):
    for i, image in enumerate(row):
        out.paste(image.crop(box), (i * cw, j * (ch + 18) + 18))
        ImageDraw.Draw(out).text((i * cw + 4, j * (ch + 18) + 3), f'{films[i][0]}, frame {frames[j]}', fill='white')
out.save(sys.argv[1])
