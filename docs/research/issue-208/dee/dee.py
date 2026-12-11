# dee.py <scene>: design D against C on the CPU. Run from $S/pt8 beside bound.py.
#   C        the sweep carries each cone's border light (the border table B, by place) inward: C_n(c) = sweep(B_n)[d][c], summed over d
#   D        a cell keeps only the sweep's transmission T_d(c) (the sweep of a border of ones, with the dump's weights), and takes the
#            far light from the border table at its own line's exit point: D_n(c) = sum_d T_d(c) B_n(exit(c, d), d)
#   DX       as D, but the sweep also carries T_d times the border place's position, and B is read where the mean exit direction leaves the box
#   straight each place's own lines (512 per cone) read where they leave the box, counted when the place sees out along them
# B_n(p, d) = sum over the 64 lines of cone d at place p of L(w) max(0, w . n) dOmega / pi: the lobe n by the lines' own cosines.
# exit(c, d) is where the line from the cell's field point along the cone's axis leaves the box. B is interpolated bilinearly
# between the places of that face; a corner place that cone d does not enter through counts with weight 0.
# The border light comes from five reads of every line: exact (full path), today (glow, direct light and THE SURROUNDINGS),
# today_direct (glow and direct light only), today_placed (glow, direct light and a place-correct surroundings term: K lines
# from the far surface's own place, read from the store of direct light), oracle and oracle_direct (the true first surface).
import sys, os, json, numpy as np
sc = sys.argv[1]; KP = int(os.environ.get('KP', '16'))
src = open('bound.py').read().split('res = {}')[0]; sys.argv = ['bound.py', sc]; exec(src)
from c2 import enters
res = {}
# Stores of direct light only, and of direct light plus the place-correct surroundings.
storeD = store.copy(); storeD[:, 0] = np.where(so[:, 0] > 0, so[:, 2], 0.); storeD[:, 3] = np.where(so[:, 10] > 0, so[:, 12], 0.)
def cosLines(n, K, seed):
    rng = np.random.default_rng(seed); u = rng.random((len(n), K, 2)); r = np.sqrt(u[..., 0]); ph = 2 * np.pi * u[..., 1]
    a = np.where(abs(n[:, 1:2]) < .9, np.array([[0, 1., 0]]), np.array([[1., 0, 0]])); t = np.cross(n, a); t /= np.linalg.norm(t, axis=1)[:, None]; b = np.cross(n, t)
    return (r * np.cos(ph))[..., None] * t[:, None] + (r * np.sin(ph))[..., None] * b[:, None] + np.sqrt(1 - u[..., 0])[..., None] * n[:, None]
def placed(o, at, origin, dirs, tag):
    # E / pi at the surface of layer `at` of the rays (origin, dirs), from K cosine lines read by place in the store of direct light
    h = o[:, at] > 0; x = origin + dirs * o[:, at + 1:at + 2]; n = o[:, at + 6:at + 9]; out = np.zeros(len(o))
    idx = np.nonzero(h)[0]
    for s in range(0, len(idx), 400000):
        q = idx[s:s + 400000]; L = cosLines(n[q], KP, s); P = np.repeat(x[q] + 0.05 * n[q], KP, 0)
        r = cread(P, L.reshape(-1, 3), 1, tag, storeD)[:, 0].reshape(-1, KP).mean(1); out[q] = (o[q, at + 3:at + 6] @ LUMv) * r
    return out
storeP = storeD.copy(); storeP[:, 0] += cached('placed-store', lambda: placed(so, 0, ws * 0, ws, 'pst'))
rD = cread(Pl, Wl, 1, sc + 'D2', storeD); rP = cread(Pl, Wl, 1, sc + 'P', storeP)
orcD = np.where(ol[:, 0] > 0, ol[:, 2], 0.); orcP = orcD + cached('placed-oracle', lambda: placed(ol, 0, Pl, Wl, 'por'))
VV = dict(exact=ex, today=r1[:, 0], today_direct=rD[:, 0], today_placed=rP[:, 0], oracle=orc, oracle_direct=orcD, oracle_placed=orcP)
RK = [k for k in VV if k != 'exact']
for k in RK:
    lo_, mi = split(VV[k]); print(f'  every border line, {k:13}: read {VV[k].sum() / ex.sum():.3f} | lost {lo_.sum() / ex.sum():.3f} | misplaced {mi.sum() / ex.sum():.3f}', flush=True)
# Where the surroundings matter: lines whose first surface has no direct light (shadowed), and their share of the exact light.
shade = (ol[:, 0] > 0) & (orcD < 1e-4)
print(f'  lines on a first surface with no direct light: {shade.mean():.3f} of lines, {ex[shade].sum() / ex.sum():.3f} of the exact light; the oracle gives them {orc[shade].sum() / max(ex[shade].sum(), 1e-12):.2f}, '
      f'with direct light only {orcD[shade].sum() / max(ex[shade].sum(), 1e-12):.2f}, with the placed term {orcP[shade].sum() / max(ex[shade].sum(), 1e-12):.2f} of their exact light', flush=True)
# T_d and the lobes of the border table.
T = sweepW(lambda d, o: np.ones(len(o)), Wdump)[2]
lw = W_[D][:, None] / M * np.ones(M)            # each line's solid angle
def Bn(vals, n):
    b = np.zeros((32, 8000)); b[D, I] = (vals.reshape(-1, M) * np.maximum(CONE[D] @ n, 0) * lw).sum(1) / np.pi; return b
def exitPlace(p, d, w=None):
    w = SRC[d] if w is None else w; t = exitT(p[None], w[None], lo, 18.)[0]; X = p + w * t; ta = [((lo[a] + 18 if w[a] > 0 else lo[a]) - p[a]) / w[a] for a in range(3)]; a = int(np.argmin(ta))
    u, v_ = (a + 1) % 3, (a + 2) % 3; fu, fv = X[u] - lo[u] - .5, X[v_] - lo[v_] - .5; i0, j0 = int(np.clip(np.floor(fu), -1, 17)), int(np.clip(np.floor(fv), -1, 17))
    out = []
    for di, wi in ((0, 1 - (fu - i0)), (1, fu - i0)):
        for dj, wj in ((0, 1 - (fv - j0)), (1, fv - j0)):
            O = np.zeros(3, int); O[a] = 18 if w[a] > 0 else -1; O[u] = i0 + di; O[v_] = j0 + dj
            if enters(d, O[None])[0]: out.append((int(ID(O[None])[0]), max(wi, 0) * max(wj, 0)))
    s = sum(x[1] for x in out); return [(i, x / s) for i, x in out] if s > 0 else []
# DX: the sweep also carries T_d times the border place's position (3 more channels), so a cell knows the mean exit point of the
# lines that get out, and reads B where that mean direction leaves the box, not where the cone's axis does.
PX = [sweepW(lambda d, o, k=k: np.clip(lo[k] + o[:, k] + .5, lo[k], lo[k] + 18), Wdump)[2] for k in range(3)]
def meanDir(c, d, p):
    if T[d][c] < 1e-9: return SRC[d]
    m = np.array([PX[k][d][c] for k in range(3)]) / T[d][c]; w = m - p; l = np.linalg.norm(w); return SRC[d] if l < 1e-6 else w / l
def dee(b, cells, cw, pts, mean=False):
    tot = 0.
    for c, wc in zip(cells, cw):
        for d in range(32):
            tot += wc * T[d][c] * sum(x * b[d][i] for i, x in exitPlace(pts[c], d, meanDir(c, d, pts[c]) if mean else None))
    return tot
def tracedUp(p, nrm, NR=400000, seed=7):
    rng = np.random.default_rng(seed); q = rng.normal(size=(NR, 3)); q /= np.linalg.norm(q, axis=1)[:, None]; q *= np.sign(q @ nrm)[:, None]
    t = trace(sc, "prad", np.concatenate([np.repeat(p[None], NR, 0), q], 1), "bup", 1, **e_).reshape(-1, 5); x = t[:, 2:]
    out = (t[:, 1] == 0) | ~((x >= lo) & (x < lo + 18)).all(1); return (t[:, 0] * out * (q @ nrm)).sum() * 2 / NR
SW = {}
def swept(k, vals, n, cells, cw):
    # C: the sweep of the lobe n of a border table, cached by read and lobe
    key = (k, tuple(np.round(n, 4)))
    if key not in SW: b = Bn(vals, n); SW[key] = sweepW(lambda d, o: b[d][ID(o)], Wdump)[2]
    return float(sum(SW[key][d][cells] @ cw for d in range(32)))
def evaluate(name, cells, cw, n, tp, lobe=None):
    # n: the normal of the traced light and the straight read; lobe: the lobe of C and D (n by default)
    lobe = n if lobe is None else lobe; cells = np.array(cells); cw = np.array(cw)
    tr = tracedUp(tp, n); r = dict(traced=tr, C={}, D={}, DX={}, straight={})
    for k in ["exact"] + RK:
        b = Bn(VV[k], lobe); r["C"][k] = swept(k, VV[k], lobe, cells, cw) if k in ("exact", "today", "today_direct", "oracle_direct") else None
        r["D"][k] = dee(b, cells, cw, pts2); r["DX"][k] = dee(b, cells, cw, pts2, True)
        if k in ('today', 'today_direct', 'today_placed'):
            lo_, mi = split(VV[k]); r["D"][k + "_lost"] = dee(Bn(lo_, lobe), cells, cw, pts2); r["D"][k + "_mis"] = dee(Bn(mi, lobe), cells, cw, pts2)
            r['DX'][k + '_lost'] = dee(Bn(lo_, lobe), cells, cw, pts2, True); r['DX'][k + '_mis'] = dee(Bn(mi, lobe), cells, cw, pts2, True)
            r["C"][k + "_lost"] = swept(k + "_lost", lo_, lobe, cells, cw) if k != "today_placed" else None
            r["C"][k + "_mis"] = swept(k + "_mis", mi, lobe, cells, cw) if k != "today_placed" else None
    r['straight'] = straight2(tp, n)
    res[name] = r
    f = lambda v: 'n/a' if v is None else f'{v / tr:.3f}'
    print(f'  {name}: traced {tr:.4f}', flush=True)
    for how in ('straight', 'C', 'D', 'DX'):
        print(f'     {how:8} ' + ' | '.join(f'{k} {f(r[how].get(k))}' for k in ['exact'] + RK) , flush=True)
    for how in ('C', 'D', 'DX'):
        print(f'     {how:8} lost/misplaced: ' + ' | '.join(f'{k} {f(r[how].get(k + "_lost"))}/{f(r[how].get(k + "_mis"))}' for k in ('today', 'today_direct', 'today_placed')), flush=True)
def straight2(p, nrm):
    W2 = CONE512.reshape(-1, 3); e = exitT(p[None], W2, lo, 18.); X2 = p[None] + W2 * e[:, None]
    hit = trace(sc, 'hit', np.concatenate([np.repeat(p[None], len(W2), 0), W2], 1), 'bst', 1).reshape(-1, 7)
    sees = (hit[:, 0] == 0) | ~((hit[:, 1:4] >= lo) & (hit[:, 1:4] < lo + 18)).all(1)
    wl = (np.repeat(W_, 512) / 512) * np.maximum(W2 @ nrm, 0) * sees / np.pi
    pe = np.concatenate([X2, W2], 1); exS = trace(sc, 'prad', pe, 'bsx', 32, **e_).reshape(-1, 5)[:, 0]; olS = trace(sc, 'lay', pe, 'bsl', NS, **e_).reshape(-1, 19)
    oD = np.where(olS[:, 0] > 0, olS[:, 2], 0.)
    vals = dict(exact=exS, today=cread(X2, W2, 1, 's1')[:, 0], today_direct=cread(X2, W2, 1, 's5', storeD)[:, 0], today_placed=cread(X2, W2, 1, 's6', storeP)[:, 0],
                oracle=light(olS, 0), oracle_direct=oD, oracle_placed=oD + placed(olS, 0, X2, W2, 's7'))
    return {k: float(wl @ v) for k, v in vals.items()}
up = np.array([0, 1., 0]); pts2 = v.points(2) + lo; CONE512 = np.load(f'{PT}/cones.npy')[:, :512]; WD, HD = 1280, 720
def cellOf(p): c = np.floor(p - lo).astype(int); return c[..., 0] + 18 * (c[..., 1] + 18 * c[..., 2])
if sc == 'w30':
    for c in (2078, 1754, 1430, 1106): evaluate(f'walk cell {c}', [c], [1.], up, pts2[c])
    d0 = Dump('w30'); a, b, c_, e = (.12, .085, .15, .12); ys, xs = np.mgrid[int(b * HD):int(e * HD), int(a * WD):int(c_ * WD)]; ys, xs = ys.ravel(), xs.ravel(); k_ = d0.dist[ys, xs] > 0
    hp = np.median(d0.p[ys[k_], xs[k_]], 0); hn = np.median(d0.n[ys[k_], xs[k_]], 0); hn /= np.linalg.norm(hn); hc = int(cellOf(hp))
    evaluate('housing underside', [hc], [1.], hn, pts2[hc])
if sc == 'cabin':
    d0 = Dump('cabin'); PATCH = dict(left=(.05, .80, .17, .95), middle=(.22, .78, .32, .92), right_of_line=(.34, .70, .42, .80))
    for name, (x0, y0, x1, y1) in PATCH.items():
        ys, xs = np.mgrid[int(y0 * HD):int(y1 * HD), int(x0 * WD):int(x1 * WD)]; ys, xs = ys.ravel(), xs.ravel(); k_ = d0.dist[ys, xs] > 0
        fp = d0.p[ys[k_], xs[k_]]; fn = d0.n[ys[k_], xs[k_]]; cs = cellOf(fp + 0.3 * fn); u, n_ = np.unique(cs, return_counts=True)
        nm = fn.mean(0); nm /= np.linalg.norm(nm); evaluate(f"near floor {name}", u.tolist(), (n_ / n_.sum()).tolist(), nm, np.median(fp, 0) + 0.05 * nm, lobe=up)
    evaluate('row 6.4 m', [4994], [1.], up, pts2[4994])
if sc == 'orbitcabin':
    for c in (2078, 1754, 1430, 1105, 781): evaluate(f'floor cell {c}', [c], [1.], up, pts2[c])
json.dump(res, open(f'{B_}/dee-{sc}.json', 'w'), indent=1)
