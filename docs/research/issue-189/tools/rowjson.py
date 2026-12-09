# Tool code (#189): prints the ground row of row.json between two Chebyshev distances, with the unread share of extra
# readouts.   rowjson.py <row.json> <lo> <hi> <takes> <readout-name>...
import sys, json, numpy as np
sys.path.insert(0, sys.argv[0].rsplit('/', 1)[0])
from readout import decode
data = json.load(open(sys.argv[1])); lo, hi = float(sys.argv[2]), float(sys.argv[3])
reads = {n: decode(f'{sys.argv[4]}/{n}.png') for n in sys.argv[5:]}
w = next(iter(reads.values())).shape[1] if reads else 0
for d in data:
    if lo <= d['cheb'] <= hi:
        extra = ' '.join(f"{n[:9]} {np.median(r[d['y'], int(0.2*w)-8:int(0.2*w)+8, 0]):.2f}" for n, r in reads.items())
        print(f"cheb {d['cheb']:5.2f} unread {d['unread']:.2f} {extra} | A {d['A']:5.1f} Pafix {d['Pafix']:5.1f} Da {d['Da']:5.1f} Da05 {d['Da05']:5.1f}")
