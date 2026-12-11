# Linear scene radiance of tone-mapped PNGs (the inverse of tonemap.glsl's fit, as #208's common.py tone()), patch means.
import sys, numpy as np
from PIL import Image
A_IN=np.array([[0.59719,0.35458,0.04823],[0.07600,0.90834,0.01566],[0.02840,0.13383,0.83777]]); A_OUT=np.array([[1.60475,-0.53108,-0.07367],[-0.10208,1.10813,-0.00605],[-0.00327,-0.07276,1.07602]])
LUM=np.array([.2126,.7152,.0722])
def inv_curve(y):
    # y = (v^2 + a v - b) / (c v^2 + d v + e): solve the quadratic for v >= 0.
    a,b,c,d,e=.0245786,.000090537,.983729,.4329510,.238081
    A=1-c*y; B=a-d*y; C=-b-e*y
    return (-B+np.sqrt(np.maximum(B*B-4*A*C,0)))/(2*A)
def linear(path, stops):
    s=np.asarray(Image.open(path).convert('RGB').resize((960,540),Image.LANCZOS)).astype(float)/255
    y=np.where(s<=.04045,s/12.92,((s+.055)/1.055)**2.4)
    v=inv_curve(np.clip(y@np.linalg.inv(A_OUT).T,0,0.97))
    return (v@np.linalg.inv(A_IN).T)/2**stops
P={'floor':(300,380,660,500),'back wall':(380,205,580,280),'ceiling':(330,40,630,120)}
stops=float(sys.argv[1]); runs=[(a.split('=')[0],linear(a.split('=')[1],stops)) for a in sys.argv[2:]]
print('patch',*[n for n,_ in runs],sep='\t')
for k,(x0,y0,x1,y1) in P.items():
    print(k,*['%.4f'%(r[y0:y1,x0:x1]@LUM).mean() for _,r in runs],sep='\t')
