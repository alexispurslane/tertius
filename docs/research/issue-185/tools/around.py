# around.py <report> <scene letter> <line> <along> [n]: light values of one line near a place, main-style RAW report.
import sys, numpy as np
rep, sc, li, x = sys.argv[1], 'Scene ' + sys.argv[2], int(sys.argv[3]), float(sys.argv[4]); n = int(sys.argv[5]) if len(sys.argv) > 5 else 8
scene = None
for line in open(rep):
    if line.startswith('Scene'): scene = line.split(',')[0]
    if line.startswith('RAW') and scene == sc and int(line.split()[1]) == li:
        v = np.array(list(map(float, line.split()[2:])))
along = np.linspace(3.5, 5.2, 1024); i = int(np.argmin(abs(along - x)))
print(' '.join(f'{along[k]:.4f}:{v[k]:.4f}' for k in range(i - n, i + n)))
