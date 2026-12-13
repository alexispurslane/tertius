# crops290.py <S> <out dir> <variants, e.g. main,v1> [boost]: 4x crops of both lamps' reflections at frame 79, phase 0,
# walk row and still row, each variant beside the path trace, at the frozen exposure of the #290 re-measure (x0.5328).
import sys, math, numpy as np
from PIL import Image, ImageDraw, ImageFont
S, out, vs = sys.argv[1], sys.argv[2], sys.argv[3].split(',')
boost = float(sys.argv[4]) if len(sys.argv) > 4 else 1.0
sys.path.insert(0, S + '/pt'); import geom
small = ImageFont.load_default(size=13); f = 79; k = 0.5328 * boost
def load(p): return np.nan_to_num(np.fromfile(p, np.float32).reshape(360, 640, 4)[..., :3])
def disp(a):
    x = np.clip(a * k, 0, None); y = np.clip(x / (1 + x), 0, 1) ** (1 / 2.2); return (y * 255 + .5).astype(np.uint8)
def label(im, text):
    d = ImageDraw.Draw(im); d.rectangle([0, 0, d.textlength(text, font=small) + 8, 19], fill=(0, 0, 0))
    d.text((4, 2), text, fill=(255, 230, 120), font=small); return im
NAME = {'main': 'main c62b194', 'v1': 'V1', 'x3': 'X3'}
for r in (26, 64):
    cols = vs + ['pt']; Z, cw, ch = 4, 48, 76
    sheet = Image.new('RGB', (2 * len(cols) * (cw * Z + 4) + 10, 2 * (ch * Z + 4) + 26), (60, 60, 60))
    for j, m in enumerate(('walk', 'still')):
        for li, x in enumerate((-2.5, 2.2)):
            cx = int(round(geom.project([x, -1.575, -7.925], f)[0])); y0 = int(geom.project([x, -1.35, -7.925], f)[1]) - 6; x0 = cx - cw // 2
            for i, v in enumerate(cols):
                a = load(f'{S}/d/pt-f{f}-r{r}.raw' if v == 'pt' else f'{S}/d/{v}-p0/r{r}/{m}.raw')
                im = Image.fromarray(disp(a)[y0:y0 + ch, x0:x0 + cw]).resize((cw * Z, ch * Z), Image.NEAREST)
                sheet.paste(label(im, 'path trace' if v == 'pt' else f'{NAME[v]} {m}'), ((li * len(cols) + i) * (cw * Z + 4) + 10 * li, j * (ch * Z + 4)))
    cap = f'roughness {r/255:.2f}, doorway walk frame 79, phase 0, 4x nearest, left and right lamp; top row walk, bottom row +256 still frames; exposure x{k:.4f} ({math.log2(k):+.2f} stops)'
    ImageDraw.Draw(sheet).text((6, 2 * (ch * Z + 4) + 5), cap, fill=(240, 240, 240), font=small)
    p = f'{out}/crop-r{r}-{"-".join(cols)}' + ('' if boost == 1 else f'-plus{round(math.log2(boost))}stops') + '.png'; sheet.save(p); print(p)
