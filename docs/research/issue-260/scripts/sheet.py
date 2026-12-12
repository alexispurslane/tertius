import sys, numpy as np
from PIL import Image
P=sys.argv[1]; names=sys.argv[2].split(','); frames=[int(f) for f in sys.argv[3].split(',')]
rows=[]
for f in frames:
    rows.append(np.concatenate([np.clip(np.asarray(Image.open(f'{P}/{n}/board-{f:06d}.png').convert('RGB'))[540:720,440:820].astype(float)*2.6,0,255).astype(np.uint8) for n in names],1))
Image.fromarray(np.concatenate(rows,0)).resize((380*len(names)*2//2*2//2*1, 180*len(frames))).save(sys.argv[4])
