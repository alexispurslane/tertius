# bound.py <scene>, run from $S/pt8 with the scripts of ../build and ../border beside it: how much far light the eye's far store can give a border place. For every line of every cone at every
# border place (64 lines per cone, as turn.py), these values of the light that arrives along the line from outside the box:
#   exact   the tracer's full path along the line ('prad': all bounces), from the place outward
#   today   the read of the far store as the engine has it: one surface per direction (cread4, 1 layer)
#   oracle  the line's own first surface, with what the far store holds for a surface: its glow and direct light plus THE
#           SURROUNDINGS (face_light.glsl), the albedo times the eye's irradiance at the surface's normal over pi
#   deep    a store of two layers per direction (cread4, 2 layers): the first surface with the distance of its back, and the
#           next surface that faces the eye behind the back
#   deep_outline  the deep store with an outline test (cread4, 3 layers): a line goes past a surface only across an outline
#   deep_backs    the deep store where every surface has a back: 0.5 m behind its front where the mesh has none
#   oracle_direct (straight read only) the oracle without the surroundings
# Every store texel and the oracle take the same light rule. The sky is black in all four (the tracer has no sky).
# Per line, read - exact splits into the lost light (below) and the misplaced light (above). The border light of each value
# and of each split is the mean of the cone's 64 lines at the place. It goes through the CPU sweep (turn.py's sweepW with the
# dump's weights) to the cells, and the cells' up lobe (CW, an even shape in each cone) is compared with the traced up light
# from outside the box ('prad' rays whose first surface lies outside the box). "straight" reads each cell's own lines at the
# point where they leave the box, with no sweep, and counts a line only when the cell sees out along it.
import sys, os, json, numpy as np
sc = sys.argv[1]; sys.argv = ['turn.py', sc, '1']
exec(open('turn.py').read().split('ROWS=dict(')[0])
from c2 import CW
B_ = f'{S}/bound'; os.makedirs(B_, exist_ok=True); NS = int(os.environ.get('NS', '4'))
LUMv = np.array([.2126, .7152, .0722])
def cached(name, f):
    p = f'{B_}/{sc}-{name}.npy'
    if not os.path.exists(p): np.save(p, f())
    return np.load(p)
# The eye's map: full light from the eye, in rgb, and the irradiance at a normal from it.
wm, om = rays(32)
Lmap = cached('map', lambda: trace(sc, 'prgb', np.concatenate([wm * 0, wm], 1), 'bmap', 64, **e_).reshape(-1, 3))
def around(al, n):
    out = np.zeros(len(n))
    for i in range(0, len(n), 4000):
        c = np.maximum(n[i:i + 4000] @ wm.T, 0) * om; E = c @ Lmap; out[i:i + 4000] = ((al[i:i + 4000] * E) @ LUMv) / np.pi
    return out
def layers(name, pts, **env):
    def f():
        o = trace(sc, 'lay', pts, 'blay', NS, **env).reshape(-1, 19); return o
    return cached(name, f)
def light(o, at):   # glow and direct plus the surroundings, of the layer at column `at`
    return np.where(o[:, at] > 0, o[:, at + 2] + around(o[:, at + 3:at + 6], o[:, at + 6:at + 9]), 0.)
# The store: rays from the eye through the texel centers, the far store's rule for the first surface (inset 1, strip sqrt 2 pi / N).
NST = 128; ws, _ = rays(NST)
so = layers('store', np.concatenate([ws * 0, ws], 1), INSET='1', STRIP=str(2 ** .5 * np.pi / NST), **e_)
L1 = light(so, 0); L2 = light(so, 10); inv = lambda t, h: np.where(h > 0, 1 / np.maximum(t, 1e-9), 0.)
store = np.stack([L1, inv(so[:, 1], so[:, 0]), np.where(so[:, 9] > 0, 1 / np.maximum(so[:, 9], 1e-9), 0.), L2, inv(so[:, 11], so[:, 10]), 0 * L1], 1)
h1 = so[:, 0] > 0
# A store with a back on every surface: where the mesh gives none, the back lies 0.5 m behind the front (or at the second surface, if nearer).
storeB = store.copy(); nb = (store[:, 2] == 0) & (store[:, 1] > 0); fb = 1 / np.maximum(store[:, 1], 1e-12) + 0.5
storeB[nb, 2] = np.maximum(1 / fb[nb], store[nb, 4])
print(f'{sc}: store {NST}: first surface {h1.mean():.3f} of texels, with a back {(so[:, 9] > 0)[h1].mean():.3f}, with a second surface {(so[:, 10] > 0)[h1].mean():.3f}; '
      f'surroundings {(L1 - so[:, 2])[h1].sum() / max(L1[h1].sum(), 1e-9):.3f} of the store light', flush=True)
def cread(P, Wd, lay, tag, st=None):
    (store if st is None else st).astype(float).tofile(f'{PT}/cs4-{tag}.bin'); np.concatenate([P, Wd], 1).astype(float).tofile(f'{PT}/ci4-{tag}.bin')
    import subprocess; subprocess.run([f'{PT}/cread4', f'{PT}/cs4-{tag}.bin', str(NST), f'{PT}/ci4-{tag}.bin', f'{PT}/co4-{tag}.bin', str(lay)], check=True, env={**os.environ, 'OMP_NUM_THREADS': str(os.cpu_count())})
    return np.fromfile(f'{PT}/co4-{tag}.bin').reshape(-1, 4)
# Lines at the border places.
Pl = np.repeat(Q, M, 0); Wl = CONE[D].reshape(-1, 3); pts = np.concatenate([Pl, Wl], 1)
ex = cached('exact', lambda: trace(sc, 'prad', pts, 'bex', NS, **e_).reshape(-1, 5)[:, 0])
ol = layers('oracle', pts, **e_); orc = light(ol, 0)
th = (so[:, 9] - so[:, 1])[(so[:, 9] > 0) & h1]
print(f'  thickness of the first surface where it has a back, m: percentiles 10/50/90 {np.round(np.percentile(th, [10, 50, 90]), 3).tolist()}', flush=True)
r1 = cread(Pl, Wl, 1, sc + '1'); r2 = cread(Pl, Wl, 2, sc + '2'); r3 = cread(Pl, Wl, 3, sc + "3"); r4 = cread(Pl, Wl, 2, sc + "4", storeB)
V4 = dict(exact=ex, today=r1[:, 0], oracle=orc, deep=r2[:, 0], deep_outline=r3[:, 0], deep_backs=r4[:, 0]); KS = ("today", "oracle", "deep", "deep_outline", "deep_backs")
print(f'  oracle direct vs the study\'s exact (rad, its first surface): {ol[:, 2].sum() / X.sum():.3f}; lines that end on the second layer: deep {(r2[:, 1] == 1).mean():.4f} with the outline test {(r3[:, 1] == 1).mean():.4f}; '
      f'places behind a surface: today {(r1[:, 1] == 3).mean():.4f} deep {(r2[:, 1] == 3).mean():.4f}', flush=True)
def split(r, e=None): d = r - (ex if e is None else e); return np.maximum(-d, 0), np.maximum(d, 0)
def table(sel, label):
    t = ex[sel].sum(); print(f'  {label}: {sel.sum()} lines, exact light {t / max(sel.sum(), 1):.4f} per line', flush=True)
    for k in KS:
        lo_, mi = split(V4[k][sel], ex[sel]); print(f'     {k:12}: read {V4[k][sel].sum() / t:.3f} of exact | lost {lo_.sum() / t:.3f} | misplaced {mi.sum() / t:.3f}', flush=True)
res = {}
lineD = np.repeat(D, M)
for d in ((14, 10) if sc == 'w30' else ()):
    table(lineD == d, f'd{d}, every border place')
table(np.ones(len(ex), bool), 'every cone, every border place')
def bord(vals): b = np.zeros((32, 8000)); b[D, I] = vals.reshape(-1, M).mean(1); return b
def swept(vals):
    B = bord(vals); return sweepW(lambda d, o: B[d][ID(o)], Wdump)[2]
fields = {k: swept(V4[k]) for k in V4}
for k in KS:
    lo_, mi = split(V4[k]); fields[k + '_lost'] = swept(lo_); fields[k + '_mis'] = swept(mi)
def cellOf(p): c = np.floor(p - lo).astype(int); return c[..., 0] + 18 * (c[..., 1] + 18 * c[..., 2])
def tracedUp(p, nrm, NR=400000, seed=7):
    rng = np.random.default_rng(seed); q = rng.normal(size=(NR, 3)); q /= np.linalg.norm(q, axis=1)[:, None]; q *= np.sign(q @ nrm)[:, None]
    t = trace(sc, 'prad', np.concatenate([np.repeat(p[None], NR, 0), q], 1), 'bup', 1, **e_).reshape(-1, 5); x = t[:, 2:]
    out = (t[:, 1] == 0) | ~((x >= lo) & (x < lo + 18)).all(1); return (t[:, 0] * out * (q @ nrm)).sum() * 2 / NR
CONE512 = np.load(f'{PT}/cones.npy')[:, :512]
def straight(p, nrm):
    # 512 lines of each cone from the point p, each weighted by its own cosine to the normal: a line counts when the cell sees
    # out along it, and it is read at the point where it leaves the box. No sweep and no cone shape.
    W2 = CONE512.reshape(-1, 3); e = exitT(p[None], W2, lo, 18.); X2 = p[None] + W2 * e[:, None]
    hit = trace(sc, 'hit', np.concatenate([np.repeat(p[None], len(W2), 0), W2], 1), 'bst', 1).reshape(-1, 7)
    sees = (hit[:, 0] == 0) | ~((hit[:, 1:4] >= lo) & (hit[:, 1:4] < lo + 18)).all(1)
    wl = (np.repeat(W_, 512) / 512) * np.maximum(W2 @ nrm, 0) * sees / np.pi
    pe = np.concatenate([X2, W2], 1); exS = trace(sc, 'prad', pe, 'bsx', 32, **e_).reshape(-1, 5)[:, 0]
    olS = trace(sc, 'lay', pe, 'bsl', NS, **e_).reshape(-1, 19)
    c1 = cread(X2, W2, 1, 's1'); c3 = cread(X2, W2, 3, 's3')
    vals = dict(exact=exS, today=c1[:, 0], oracle=light(olS, 0), oracle_direct=np.where(olS[:, 0] > 0, olS[:, 2], 0.), deep=cread(X2, W2, 2, 's2')[:, 0], deep_outline=c3[:, 0], deep_backs=cread(X2, W2, 2, "s4", storeB)[:, 0])
    out = {}
    for k, r in vals.items():
        out[k] = float(wl @ r)
        if k != 'exact': out[k + '_lost'] = float(wl @ np.maximum(exS - r, 0)); out[k + '_mis'] = float(wl @ np.maximum(r - exS, 0))
    # Why today's read loses: each lost line by where it ended. On its own texel, the place behind a surface, or behind a surface
    # that has no back (solid to infinity in a store of two layers), inside the surface's slab (a deep store keeps it), or past
    # its back (a deep store lets the line go on).
    lost = wl * np.maximum(exS - c1[:, 0], 0); t = c1[:, 2].astype(int); li = c1[:, 3]; how = c1[:, 1]; bk = store[t, 2]
    cls = dict(own_texel=how == 2, place_behind=how == 3, no_back=(how == 0) & (bk == 0), inside_slab=(how == 0) & (bk > 0) & (li >= bk), past_back=(how == 0) & (bk > 0) & (li < bk))
    out['why_lost'] = {k: float(lost[m].sum() / max(lost.sum(), 1e-12)) for k, m in cls.items()}
    # How far the line ran past the surface that ended it: the line's distance over the surface's distance there.
    m = (how == 0) & (lost > 0); out['lost_depth_ratio_p50'] = float(np.median(store[t[m], 1] / np.maximum(li[m], 1e-12))) if m.any() else 0.
    return out
KR = KS + ('oracle_direct',)
def report(name, cells, p, nrm, wts, cw=None, tp=None):
    # cells weighted by cw for the sweep; the traced light and the straight read at the point tp (the cell's point by default)
    tp = p if tp is None else tp; cw = np.ones(len(cells)) / len(cells) if cw is None else cw
    tr = tracedUp(tp, nrm); st_ = straight(tp, nrm); sw = {k: float(sum(wts[d] * (fields[k][d][cells] @ cw) for d in range(32))) for k in fields}
    res[name] = dict(cells=[int(c) for c in cells], weights=list(map(float, cw)), point=tp.tolist(), normal=nrm.tolist(), traced=tr, straight=st_, swept=sw)
    print(f'  {name}: cells {cells.tolist()}, point {np.round(tp, 2).tolist()}, traced from outside (full path) {tr:.4f}', flush=True)
    print(f'     straight exact {st_["exact"] / tr:.3f} | ' + ' | '.join(f'{k} {st_[k] / tr:.3f} (lost {st_[k + "_lost"] / tr:.3f}, misplaced {st_[k + "_mis"] / tr:.3f})' for k in KR), flush=True)
    print(f'     swept    exact {sw["exact"] / tr:.3f} | ' + ' | '.join(f'{k} {sw[k] / tr:.3f} (lost {sw[k + "_lost"] / tr:.3f}, misplaced {sw[k + "_mis"] / tr:.3f})' for k in KS), flush=True)
    print(f'     why today loses (straight, share of its lost light): ' + ', '.join(f'{k} {x:.2f}' for k, x in st_['why_lost'].items()) + f'; median line depth over surface depth where it ended {st_["lost_depth_ratio_p50"]:.2f}', flush=True)
up = CW[:, 2]; pts2 = v.points(2) + lo; UP = np.array([0, 1., 0]); WD, HD = 1280, 720
if sc == 'w30':
    for c in (2078, 1754, 1430, 1106): report(f'walk cell {c}', np.array([c]), pts2[c], UP, up)
    d0 = Dump('w30'); a, b, c_, e = (.12, .085, .15, .12); ys, xs = np.mgrid[int(b * HD):int(e * HD), int(a * WD):int(c_ * WD)]; ys, xs = ys.ravel(), xs.ravel(); k_ = d0.dist[ys, xs] > 0
    hp = np.median(d0.p[ys[k_], xs[k_]], 0); hn = np.median(d0.n[ys[k_], xs[k_]], 0); hn /= np.linalg.norm(hn); hc = int(cellOf(hp))
    wn = np.array([np.maximum(CONE[d] @ hn, 0).mean() * W_[d] / np.pi for d in range(32)])
    report('housing underside', np.array([hc]), pts2[hc], hn, wn)
if sc == 'cabin':
    d0 = Dump('cabin'); PATCH = dict(left=(.05, .80, .17, .95), middle=(.22, .78, .32, .92), right_of_line=(.34, .70, .42, .80))
    for name, (x0, y0, x1, y1) in PATCH.items():
        ys, xs = np.mgrid[int(y0 * HD):int(y1 * HD), int(x0 * WD):int(x1 * WD)]; ys, xs = ys.ravel(), xs.ravel(); k_ = d0.dist[ys, xs] > 0
        fp = d0.p[ys[k_], xs[k_]]; fn = d0.n[ys[k_], xs[k_]]; cs = cellOf(fp + 0.3 * fn); u, n_ = np.unique(cs, return_counts=True)
        nm = fn.mean(0); nm /= np.linalg.norm(nm); at = np.median(fp, 0) + 0.05 * nm
        report(f'near floor {name}', u, None, nm, up, cw=n_ / n_.sum(), tp=at)
    report('row 6.4 m', np.array([4994]), pts2[4994], UP, up)
json.dump(res, open(f'{B_}/{sc}.json', 'w'), indent=1)
np.savez(f'{B_}/{sc}-lines.npz', **{k: V4[k].astype(np.float32) for k in V4}, D=D, I=I, end1=r1[:, 1].astype(np.int8), end2=r2[:, 1].astype(np.int8), end3=r3[:, 1].astype(np.int8))
