"""Research tool code of #73: reads one packed dump of the research hook (tools/research73/reduce.py on
research/issue-73-dump) into per-level arrays in the form of replay67.Frame."""
import numpy as np
import replay67 as r

VARIANTS = ["main 4x4x4 group", "2x2x2 group", "center +0.5", "center +0.25", "center +0",
            "surface +0", "surface +0.1", "surface +0.1, shadow at group", "fragment mean", "group place, no sun",
            "axis offset +0", "axis offset +0.1"]


class Packed:
    def __init__(self, path):
        z = np.load(path)
        self.z = z
        self.grids = z["grids"].astype(np.float64)
        s = z["surfaces"]
        self.words = s
        area = s[:, 0:4].view(np.int32).astype(np.float64)
        color = s[:, 4:8].astype(np.float64)
        source = s[:, 8:11].copy().view(np.float32).astype(np.float64)
        self.flat_area, self.flat_color, self.flat_source = area, color, source
        g = z["group"].astype(np.float64).reshape(r.TILES, 6, 8)
        self.group_total, self.group_gray = g[..., 0:3], g[..., 4:7]
        self.place = z["place"].astype(np.float64)
        self.faces = z["faces"].astype(np.int64)
        self.light = z["light"].astype(np.float64)          # (n, 10, 6)
        self.samples = z["samples"]
        self.index = {int(k): i for i, k in enumerate(self.faces)}
        self.area = [self.level(area, l) for l in range(r.LEVELS)]
        self.color = [self.level(color, l) for l in range(r.LEVELS)]
        self.source = [self.level(source, l) for l in range(r.LEVELS)]
        self.diffuse = z["diffuse"].astype(np.float64)

    @staticmethod
    def level(flat, l):
        n = r.SIDE[l]
        per_cell = flat.reshape(r.CELLS, 6, *flat.shape[1:])
        return per_cell[r.FIRST[l]:r.FIRST[l] + n ** 3].reshape(n, n, n, 6, *flat.shape[1:])

    def face(self, l, c, side):
        n = r.SIDE[l]
        return (r.FIRST[l] + c[0] + n * (c[1] + n * c[2])) * 6 + side
