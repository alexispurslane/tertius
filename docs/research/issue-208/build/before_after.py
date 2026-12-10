# before_after.py: the engine's up lobes of the floor row's cells, before design C ($S/pt8/dump) and with it ($S/pt8/dumpf), against the traced light of
# at most two surfaces and of all (results/lobes_by_surfaces.txt). The near part of both dumps is the same light, so the change is the far light's.
import re,sys
from vol import *
import vol
txt='\n'+open(sys.argv[1]).read(); ROW=dict(orbitcabin=[2078,1754,1430,1105,781],w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])
for sc,row in ROW.items():
    c=np.array(row); a=Vol(sc); P=a.point(2,c); q=txt[txt.index('\n'+sc+' up lobe')+1:].split('\n')[1:len(c)+1]
    t=np.array([[float(x) for x in re.findall(r'\d+\.\d+',re.sub(r'^dist \S+ \|','',l))[:8]] for l in q]); two=t[:,[1,2,5,6]].sum(1); al=two+t[:,3]+t[:,7]
    p=vol.PT; vol.PT=p+'/f'; os.makedirs(vol.PT,exist_ok=True); os.path.lexists(vol.PT+'/dump') or os.symlink(p+'/dumpf',vol.PT+'/dump'); b=Vol(sc); vol.PT=p
    A,B=[v.filtered[FIRST[2]+c,2,:3]@LUM for v in (a,b)]
    for i in range(len(c)): print(f'{sc:10} {np.abs(P[i]).max():.1f} m | before {A[i]:.4f} with C {B[i]:.4f} | traced: two surfaces {two[i]:.4f} all {al[i]:.4f} | over two surfaces {A[i]/two[i]:.3f} -> {B[i]/two[i]:.3f} | over all {A[i]/al[i]:.3f} -> {B[i]/al[i]:.3f}')
    k=4; print(f'{sc:10} mean of the first four | before {A[:k].mean():.4f} with C {B[:k].mean():.4f} traced two {two[:k].mean():.4f} all {al[:k].mean():.4f} | over two {A[:k].mean()/two[:k].mean():.3f} -> {B[:k].mean()/two[:k].mean():.3f} | over all {A[:k].mean()/al[:k].mean():.3f} -> {B[:k].mean()/al[:k].mean():.3f}')
