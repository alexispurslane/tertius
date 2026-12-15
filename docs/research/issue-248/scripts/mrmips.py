# mrmips.py <glb>...: for each metallic-roughness map, the mean metallic (B) of the texels that are metal (B > 0.5) at
# level 0, and the mean of the same places read at box-filtered levels 2, 4 and 6, with the share of the map that is metal.
import sys, json, struct, io, numpy as np
from PIL import Image
for path in sys.argv[1:]:
    data = open(path, 'rb').read()
    n = struct.unpack_from('<I', data, 12)[0]; js = json.loads(data[20:20 + n]); off = 20 + n
    binlen = struct.unpack_from('<I', data, off)[0]; bin_ = data[off + 8: off + 8 + binlen]
    mr = set()
    for m in js.get('materials', []):
        t = m.get('pbrMetallicRoughness', {}).get('metallicRoughnessTexture')
        if t: mr.add(js['textures'][t['index']]['source'])
    print(path.split('/')[-2], 'materials', len(js.get('materials', [])), 'metallic-roughness images', len(mr))
    for i in sorted(mr):
        img = js['images'][i]; bv = js['bufferViews'][img['bufferView']]
        raw = bin_[bv.get('byteOffset', 0): bv.get('byteOffset', 0) + bv['byteLength']]
        a = np.asarray(Image.open(io.BytesIO(raw)).convert('RGB'), np.float32)[:, :, 2] / 255
        metal = a > 0.5
        out = [f'{img.get("name", i)} {a.shape[1]}x{a.shape[0]} metal share {metal.mean():.2f} level0 {a[metal].mean() if metal.any() else 0:.2f}']
        for k in (2, 4, 6):
            s = 2 ** k; h, w = a.shape[0] // s * s, a.shape[1] // s * s
            m = a[:h, :w].reshape(h // s, s, w // s, s).mean((1, 3))
            up = np.repeat(np.repeat(m, s, 0), s, 1)
            mm = metal[:h, :w]
            out.append(f'L{k} {up[mm].mean() if mm.any() else 0:.2f}')
        print('  ', ' '.join(out))
