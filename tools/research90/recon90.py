"""RESEARCH tool code of #90, never for merge: rebuilds a pixel's volume read (volume_receive.glsl applyLightVolume, diffuse part) from a dump, at fixed points of
the frame, per grid. A point: its place in the frame (m), its geometric and shading normal."""
import sys; sys.path.insert(0,'tools/research90'); sys.path.insert(0,sys.argv[0].rsplit('/',1)[0])
import numpy as np, dump90 as d, gbuf90 as g
SIDES=d.SIDES; FIRST=d.FIRST
def filtered_all(dump_words_prefix):
    words=np.fromfile(dump_words_prefix+'-words.bin',np.uint32)
    offs=[int(v)//4 for v in open(dump_words_prefix+'-meta.txt').read().split('\n')[0].split()]
    f=offs[6]
    return words[f:f+d.CELLS*12*4].view(np.float32).reshape(d.CELLS,12,4).astype(np.float64)
def lobes(F, cells, n):
    w=n*n
    return (w[:,0,None]*F[cells,0+(n[:,0]<0).astype(int)]+w[:,1,None]*F[cells,2+(n[:,1]<0).astype(int)]
            +w[:,2,None]*F[cells,4+(n[:,2]<0).astype(int)])
def read(prefix, frame_pos, ng, ns):
    D=d.load(prefix); F=filtered_all(prefix)
    pos=frame_pos+D['anchor']    # camera-relative
    out=[]; remaining=np.ones(len(pos)); total=np.zeros((len(pos),4)); total[:,3]=1
    for L in range(3):
        grid=D['grids'][L]; w=grid[3]; side=SIDES[L]
        p=(pos-grid[:3])/w
        share=np.clip(0.5*side-1.5-np.abs(pos/w).max(1),0,1)
        weight=remaining*share
        local=np.clip(p+0.45*ng-0.5,0,side-1); base=np.floor(local).astype(int); f=local-base
        acc=np.zeros((len(pos),4))
        for i in range(8):
            c=np.array([i%2,(i//2)%2,i//4]); ww=np.where(c==1,f,1-f).prod(1)
            cc=np.minimum(base+c,side-1); idx=FIRST[L]+cc[:,0]+side*(cc[:,1]+side*cc[:,2])
            acc+=ww[:,None]*lobes(F,idx,ns)
        contrib=weight[:,None]*(acc-np.array([0,0,0,1.0]))
        total+=contrib; remaining=remaining-weight
        out.append((weight,contrib))
    return out,total
