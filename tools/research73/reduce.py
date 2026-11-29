"""RESEARCH tool code of #73, never for merge: packs one dump of the research hook (research/issue-73-dump) into one
compressed .npz that fits a GPU job's return.

usage: reduce.py <dump prefix> <out.npz>

The .npz holds:
  grids      (3, 4) float32: each grid's lowest corner relative to the camera (m) and its cell width (m)
  surfaces   (CELLS * 6, 12) uint32: every cell face's SurfaceBucket after the restriction
  group      (TILES * 6, 8) float32: each lighting group's light per side (total rgb, w; grayKept rgb, w)
  diffuse    (CELLS, 6, 4) float16: the filtered diffuse lobes of the second bounce
  place      (CELLS * 6, 4) int32: the capture's sums of area x place in the cell (1/1024 cell) and fragment count
  faces      (n,) int32: the cell faces with paint, as cell x 6 + side
  light      (n, 12, 6) float16: their light at each place variant (total rgb, grayKept rgb)
  samples    (n, 16, 4) uint8: their first 16 fragments: place in the cell (1/256 cell) and area / 2
  pixels     (m, 2) int32, distance (m,) float32, octa (m, 2) float32: the pixels of #67's six regions
  size       (2,) int32: the targets' width and height
"""
import math
import sys

import numpy as np

LEVELS, REACH, DIRS, VARIANTS, SAMPLES = 3, 16, 32, 12, 16
SIDE = [REACH, REACH, REACH + 2]
CELLS = sum(s ** 3 for s in SIDE)
FIRST = [0, REACH ** 3, 2 * REACH ** 3]
TILES = 344
REGIONS = {"dark canopy": (1100, 150, 150, 100), "overhead panel": (770, 65, 120, 130), "left wall": (20, 350, 200, 150),
           "cabin floor": (700, 600, 200, 80), "console beside the display": (852, 515, 30, 25), "right wall": (980, 560, 70, 140)}


def coordinates(cell):
    level = 2 if cell >= FIRST[2] else 1 if cell >= FIRST[1] else 0
    local, s = cell - FIRST[level], SIDE[level]
    return level, np.array([local % s, (local // s) % s, local // (s * s)])


def main(prefix, out):
    W = np.fromfile(f"{prefix}-words.bin", dtype=np.uint32)
    F = W.view(np.float32)
    meta = [int(v) for v in open(f"{prefix}-meta.txt").read().split()[9:]]
    surf, end, research = meta[0] // 4, meta[3] // 4, meta[4] // 4
    grids = F[0:4 * LEVELS].reshape(LEVELS, 4).copy()
    surfaces = W[surf:surf + CELLS * 6 * 12].reshape(CELLS * 6, 12).copy()
    group = F[surf + CELLS * 6 * 12: surf + CELLS * 6 * 12 + TILES * 6 * 8].reshape(TILES * 6, 8).copy()
    diffuse = F[end - CELLS * 12 * 4:end].reshape(CELLS, 12, 4)[:, 0:6].astype(np.float16)
    samples_all = F[research:research + CELLS * 6 * SAMPLES * 4].reshape(CELLS * 6, SAMPLES, 4)
    at = research + CELLS * 6 * SAMPLES * 4
    place = W[at:at + CELLS * 6 * 4].view(np.int32).reshape(CELLS * 6, 4).copy()
    at += CELLS * 6 * 4
    light_all = F[at:at + CELLS * 6 * VARIANTS * 8].reshape(CELLS * 6, VARIANTS, 8)
    faces = np.nonzero(np.any(surfaces[:, 4:8] != 0, axis=1))[0].astype(np.int32)
    light = light_all[faces][:, :, [0, 1, 2, 4, 5, 6]].astype(np.float16)
    samples = np.zeros((len(faces), SAMPLES, 4), np.uint8)
    for i, k in enumerate(faces):
        level, c = coordinates(int(k) // 6)
        g = grids[level]
        count = min(int(place[k, 3]), SAMPLES)
        if count == 0:
            continue
        s = samples_all[k, :count]
        local = (s[:, 0:3] - g[0:3]) / g[3] - c
        samples[i, :count, 0:3] = np.clip(np.round(local * 256), 0, 255).astype(np.uint8)
        samples[i, :count, 3] = np.clip(np.round(s[:, 3] / 2), 0, 255).astype(np.uint8)
    dist = np.fromfile(f"{prefix}-distance.bin", np.float32)
    H = int(round(math.sqrt(dist.size * 9 / 16)))
    Wd = dist.size // H
    if H * Wd != dist.size:
        # Not 16:9: keep the volume only (the counts need no pixels).
        np.savez_compressed(out, grids=grids, surfaces=surfaces, group=group, diffuse=diffuse, place=place, faces=faces,
                            light=light, samples=samples, pixels=np.zeros((0, 2), np.int32),
                            distance=np.zeros(0, np.float32), octa=np.zeros((0, 2), np.float32),
                            size=np.array([0, 0], np.int32))
        print(f"{out}: {len(faces)} faces with paint, no pixels (the targets are not 16:9)")
        return
    dist = dist.reshape(H, Wd)
    nrm = np.fromfile(f"{prefix}-normals.bin", np.float32).reshape(H, Wd, 4)
    s = Wd / 1280
    pix = []
    for (x0, y0, w0, h0) in REGIONS.values():
        ys, xs = np.mgrid[int(y0 * s):int((y0 + h0) * s), int(x0 * s):int((x0 + w0) * s)]
        pix.append(np.stack([xs.ravel(), ys.ravel()], -1))
    pix = np.unique(np.concatenate(pix), axis=0).astype(np.int32)
    np.savez_compressed(out, grids=grids, surfaces=surfaces, group=group, diffuse=diffuse, place=place, faces=faces,
                        light=light, samples=samples, pixels=pix, distance=dist[pix[:, 1], pix[:, 0]],
                        octa=nrm[pix[:, 1], pix[:, 0], 2:4], size=np.array([Wd, H], np.int32))
    print(f"{out}: {len(faces)} faces with paint, {len(pix)} region pixels, targets {Wd} x {H}")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
