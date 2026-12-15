# strip.py <cone take> <point take> <film> <first> <count> <step> <x0,y0,x1,y1> <out>: crops of consecutive frames, cone row above point row.
import sys, numpy as np
from PIL import Image
a, b, film, k0, n, st = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4]), int(sys.argv[5]), int(sys.argv[6])
x0, y0, x1, y1 = map(int, sys.argv[7].split(','))
rows = [np.concatenate([np.asarray(Image.open(f'{t}/{film}-{k0 + i * st:06d}.png').convert('RGB'))[y0:y1, x0:x1] for i in range(n)], 1) for t in (a, b)]
Image.fromarray(np.concatenate(rows, 0)).save(sys.argv[8])
