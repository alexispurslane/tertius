"""RESEARCH tool code of #90, never for merge: compares the light volume's dumps of two walk frames array by array, on the
cell faces that both frames hold, matched in world cells, so that a snap's change of the grid's place cancels.

A dump (VulkanRenderer.DebugDumpVolume) is <prefix>-words.bin, the buffer's words, and <prefix>-meta.txt: the byte
offsets of the grids, the surfaces' records, their places, the faces' light, the field, the bounce light, the filtered
lobes and the end, then "tick T anchor x y z". The anchor is the frame's origin relative to the camera, so a grid's
world cell of its cell c is round((grid.xyz - anchor) / width) + c.

The selection: the cell faces of side `side` (0 +x, 1 -x, 2 +y, 3 -y, 4 +z, 5 -z) whose world place lies in the box
--box x0 x1 y0 y1 z0 z1 (m, in the frame), and with paint in both frames for the per-face arrays.

For each grid and each array it prints the faces compared, the sum of the change of their red over the sum of their
red (relative change), and the largest relative change of one face:
  capture   the area of the face (surfaces.areaNormal.w)
  paint     the face's colored paint sum (surfaces.color.r)
  facelight the face's direct light (faceLight.total.r)
  outgoing  the light that the face sends (surfaces.source.r after the outgoing pass)
  bounce    the incoming light of the bounce pass at the face (bounce.r)
  filtered  the diffuse lobe that a pixel reads at the face (filtered[cell * 12 + side].r)
  field     the outgoing light of the cell in each direction (field, high halves), over all directions
usage: dump90.py <prefix A> <prefix B> --side 1 --box x0 x1 y0 y1 z0 z1
"""
import argparse

import numpy as np

LEVELS = 3
SIDES = (16, 16, 18)
DIRECTIONS = 32
CELLS = sum(s ** 3 for s in SIDES)
FIRST = (0, SIDES[0] ** 3, SIDES[0] ** 3 + SIDES[1] ** 3)


def load(prefix):
    words = np.fromfile(prefix + "-words.bin", dtype=np.uint32)
    lines = open(prefix + "-meta.txt").read().split("\n")
    offsets = [int(v) // 4 for v in lines[0].split()]
    meta = lines[1].split()
    tick = int(meta[1])
    anchor = np.array([float(v) for v in meta[3:6]])
    grids = words[0:12].view(np.float32).reshape(3, 4).astype(np.float64)
    _, surfaces, _, facelight, field, bounce, filtered, _ = offsets
    s = words[surfaces:surfaces + CELLS * 6 * 12].reshape(CELLS * 6, 3, 4)
    return {
        "tick": tick,
        "anchor": anchor,
        "grids": grids,
        "capture": s[:, 0, 3].view(np.int32).astype(np.float64),
        "paint": s[:, 1, 0].astype(np.float64),
        "outgoing": s[:, 2, 0].view(np.float32).astype(np.float64),
        "facelight": words[facelight:facelight + CELLS * 6 * 8].view(np.float32).reshape(CELLS * 6, 8)[:, 0].astype(np.float64),
        "bounce": words[bounce:bounce + CELLS * 6 * 4].view(np.float32).reshape(CELLS * 6, 4)[:, 0].astype(np.float64),
        "filtered": words[filtered:filtered + CELLS * 12 * 4].view(np.float32).reshape(CELLS, 12, 4)[:, :, 0].astype(np.float64),
        "field": words[field:field + CELLS * DIRECTIONS * 4].reshape(CELLS * DIRECTIONS, 4),
    }


def world_cells(d, level):
    """The world cell of each of the level's cells, and its center in the frame (m)."""
    side = SIDES[level]
    g = d["grids"][level]
    w = g[3]
    low = np.round((g[:3] - d["anchor"]) / w).astype(np.int64)
    i = np.arange(side ** 3)
    c = np.stack([i % side, (i // side) % side, i // (side * side)], axis=1)
    cell = low + c
    return cell, (cell + 0.5) * w


def outgoing_halves(field_words, level):
    """The red of the outgoing light (high half of the first word) of each cell, summed over the directions."""
    n = SIDES[level] ** 3
    start = DIRECTIONS * FIRST[level]
    red = field_words[start:start + DIRECTIONS * n, 0]
    high = (red >> 16).astype(np.uint16).view(np.float16).astype(np.float64)
    return high.reshape(DIRECTIONS, n).sum(axis=0)


def compare(a, b, side, box):
    rows = []
    for level in range(LEVELS):
        cells_a, centers_a = world_cells(a, level)
        cells_b, _ = world_cells(b, level)
        inside = np.all((centers_a >= box[0::2]) & (centers_a <= box[1::2]), axis=1)
        key_b = {tuple(c): k for k, c in enumerate(cells_b)}
        pairs = [(k, key_b[tuple(c)]) for k, c in enumerate(cells_a) if inside[k] and tuple(c) in key_b]
        if not pairs:
            rows.append((level, "none", 0, 0.0, 0.0))
            continue
        ka = np.array([p[0] for p in pairs])
        kb = np.array([p[1] for p in pairs])
        fa = (FIRST[level] + ka) * 6 + side
        fb = (FIRST[level] + kb) * 6 + side
        painted = (a["capture"][fa] > 0) & (b["capture"][fb] > 0)
        for name in ("capture", "paint", "facelight", "outgoing", "bounce"):
            va, vb = a[name][fa][painted], b[name][fb][painted]
            rows.append((level, name, int(painted.sum()), *changes(va, vb)))
        va = a["filtered"][FIRST[level] + ka, side]
        vb = b["filtered"][FIRST[level] + kb, side]
        rows.append((level, "filtered", len(ka), *changes(va, vb)))
        oa = outgoing_halves(a["field"], level)[ka]
        ob = outgoing_halves(b["field"], level)[kb]
        rows.append((level, "field", len(ka), *changes(oa, ob)))
    return rows


def changes(va, vb):
    total = np.abs(va).sum()
    if total == 0:
        return 0.0, 0.0
    rel = np.abs(vb - va) / np.maximum(np.abs(va), 1e-12 + 1e-3 * np.abs(va).max())
    return float(np.abs(vb - va).sum() / total), float(rel.max())


def main():
    p = argparse.ArgumentParser()
    p.add_argument("a")
    p.add_argument("b")
    p.add_argument("--side", type=int, default=1)
    p.add_argument("--box", type=float, nargs=6, default=[-1e9, 1e9, -1e9, 1e9, -1e9, 1e9])
    args = p.parse_args()
    a, b = load(args.a), load(args.b)
    print(f"ticks {a['tick']} -> {b['tick']}, side {args.side}, box {args.box}")
    print("| grid | array | faces | sum of change / sum | largest change of one face |")
    print("|---|---|---|---|---|")
    for level, name, n, rel, top in compare(a, b, args.side, np.array(args.box)):
        print(f"| {('0.25', '0.5', '1')[level]} m | {name} | {n} | {rel:.4f} | {top:.3f} |")


if __name__ == "__main__":
    main()
