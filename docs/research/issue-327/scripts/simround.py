# A scalar model of one light's two histories: the long one (48 frames) and the short one (4), each rounded to the
# shared exponent's 9-bit mantissa or kept in full floats. It prints 1 - D/S of the summed histories after 120 frames.
import numpy as np
rng = np.random.default_rng(1)
def rnd(c):
    e = np.floor(np.log2(np.maximum(c, 1e-30)))
    step = 2.0 ** (e - 8)
    return np.round(c / step) * step
def run(noise, mu=0.008, pixels=20000, frames=180, round_long=True, round_short=True, warm=0.0, clip=True):
    D = np.zeros(pixels); S = np.zeros(pixels); out = []
    for t in range(frames):
        F = mu * (1 - warm * np.exp(-t / 10.0)) * noise(pixels)
        n = min(t + 1, 48); m = min(t + 1, 4)
        if t == 0:
            D = F.copy(); S = F.copy()
        else:
            lim = np.minimum(F, 2 * S + 0.02 * mu / 0.03) if clip else F
            D = D + (F - D) / n
            S = S + (lim - S) / m
        if round_long: D = rnd(D)
        if round_short: S = rnd(S)
        if t >= 120: out.append(1 - D.sum() / S.sum())
    return 100 * np.mean(out)
shapes = {
 'lognormal 0.03': lambda n: rng.lognormal(-0.03**2 / 2, 0.03, n),
 'lognormal 0.10': lambda n: rng.lognormal(-0.10**2 / 2, 0.10, n),
 'lognormal 0.30': lambda n: rng.lognormal(-0.30**2 / 2, 0.30, n),
 'lognormal 0.60': lambda n: rng.lognormal(-0.60**2 / 2, 0.60, n),
 'hits 12 of 16':  lambda n: rng.binomial(16, 0.75, n) / 12.0,
 'hits 2 of 16':   lambda n: rng.binomial(16, 0.125, n) / 2.0,
}
print('1 - D/S in %:            rounded long   float long   rounded, warm-up 10 %   float, warm-up 10 %   rounded, no clip')
for name, f in shapes.items():
    print(f'  {name:16} {run(f):+12.2f} {run(f, round_long=False):+12.2f} {run(f, warm=0.1):+18.2f} {run(f, round_long=False, warm=0.1):+18.2f} {run(f, clip=False):+18.2f}')
