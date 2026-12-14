# diffimg.py <main.mkv> <fix.mkv> <frame> <out prefix> <gain>: the frame of each film as PNG, and the signed difference
# fix minus main, amplified by <gain> around mid gray (brighter: the fix is lighter).
import sys, subprocess, numpy as np
from PIL import Image
a, b, n, out, gain = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4], float(sys.argv[5])
def frame(p):
    subprocess.run(['ffmpeg', '-v', 'error', '-y', '-i', p, '-vf', f'select=eq(n\\,{n})', '-frames:v', '1', '/tmp/_f.png'], check=True)
    return np.asarray(Image.open('/tmp/_f.png').convert('RGB'), float)
A, B = frame(a), frame(b)
Image.fromarray(A.astype(np.uint8)).save(f'{out}-main.png'); Image.fromarray(B.astype(np.uint8)).save(f'{out}-fix.png')
d = np.clip(128 + gain * (B - A).mean(-1), 0, 255).astype(np.uint8)
Image.fromarray(d).save(f'{out}-diff.png')
print(out, 'mean', (B - A).mean(), 'p99 abs', np.percentile(np.abs(B - A).mean(-1), 99))
