# mean.py <folder> <out.png>: the mean of a folder's captures, in linear light. Readouts hold codes, so pass "raw" as a third argument for them.
import sys,glob,numpy as np; from PIL import Image
f=sorted(glob.glob(sys.argv[1]+'/*.png')); raw=len(sys.argv)>3; s=0
for p in f:
    v=np.asarray(Image.open(p).convert('RGB'),float)/255; s=s+(v if raw else np.where(v<=.04045,v/12.92,((v+.055)/1.055)**2.4))
v=s/len(f); v=v if raw else np.where(v<=.0031308,12.92*v,1.055*v**(1/2.4)-.055)
Image.fromarray((255*v+.5).astype(np.uint8)).save(sys.argv[2]); print(len(f),'captures')
