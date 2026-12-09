# floor.py <out.png> <bin>...: the hard edges of the volume-only view on the floor (code 4), for each probe; writes a
# picture per probe: the floor's view at 4x gain with its hard edges in red.
import sys, numpy as np
from PIL import Image
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from volmap import hard_edges
def load(path):
    a = np.fromfile(path, dtype=np.float32).reshape(-1, 4)
    w = int(a[:, 3].max()); a = a[: (a.shape[0] // w) * w].reshape(-1, w, 4)
    tr = a[..., 2] > 0.5; h = np.nonzero(tr.any(axis=1))[0].max() + 1
    return a[:h, :, 1], a[:h, :, 0], np.round(a[:h, :, 2])
def main():
    out = sys.argv[1]; scale = None; tiles = []
    for b in sys.argv[2:]:
        v, blind, code = load(b)
        floor = code == 4
        # away from the walker: floor pixels with no non-floor pixel of the person within 24 px (the person's box)
        person = (code != 4) & (np.arange(v.shape[1])[None, :] > 380) & (np.arange(v.shape[1])[None, :] < 470) & (np.arange(v.shape[0])[:, None] > 230)
        from scipy.ndimage import binary_dilation
        near = binary_dilation(person, iterations=24)
        n_all, m_all = hard_edges(v, floor)
        n_open, m_open = hard_edges(v, floor & ~near)
        print(b, 'floor hard edges', n_all, 'open floor (24 px from the walker)', n_open)
        if scale is None: scale = 1.0 / np.percentile(v[floor], 99)
        g = np.clip(v * scale * 4, 0, 1) ** (1 / 2.2)
        rgb = np.stack([g, g, g], -1); rgb[~floor] *= 0.3
        rgb[m_all] = (1, 0, 0)
        tiles.append(rgb)
    img = np.concatenate(tiles, axis=1)
    Image.fromarray((img * 255).astype(np.uint8)).save(out)
if __name__ == "__main__":
    main()
