# maps.py <bin> : load a volmap probe -> (blind, luma, traced) arrays
import numpy as np
def load(path):
    a = np.fromfile(path, dtype=np.float32).reshape(-1, 4)
    w = int(a[0, 3]) if a[0, 3] > 0 else int(a[a[:, 3] > 0][0, 3])
    h = a.shape[0] // w
    # the image may be larger than the viewport: rows are of the image's width
    return a, w
def load_map(path, w, h, iw=None):
    a = np.fromfile(path, dtype=np.float32).reshape(-1, 4)
    iw = iw or w
    a = a[: (a.shape[0] // iw) * iw].reshape(-1, iw, 4)[:h, :w]
    traced = a[..., 2] > 0.5
    return np.where(traced, np.clip(a[..., 0], 0, 1), 0.0), np.where(traced, a[..., 1], 0.0), traced
def hard_edges(b):
    return int((np.abs(np.diff(b, axis=0)) > 0.5).sum() + (np.abs(np.diff(b, axis=1)) > 0.5).sum())
def rel_edges(v, traced, floor=1e-4):
    # pairs of neighbors whose values differ by more than 1/2 of the local value (the larger of the two)
    n = 0
    for ax in (0, 1):
        d = np.abs(np.diff(v, axis=ax)); m = np.maximum(v[:-1] if ax == 0 else v[:, :-1], v[1:] if ax == 0 else v[:, 1:])
        t = (traced[:-1] & traced[1:]) if ax == 0 else (traced[:, :-1] & traced[:, 1:])
        n += int(((d > 0.5 * m) & t & (m > floor)).sum())
    return n
