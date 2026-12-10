# turnpost.py: the tables of the turned-lines study from turn-<scene>.json.
from common import *
import json
EV=2.680; d0=Dump('w30'); lo=None
def levels_per(sc,res):
    # the floor's display level change per unit of E/pi at each row cell, at the walk's base exposure: the median floor pixel inside the cell's x and z
    import sys; sys.path.insert(0,PT); from sweepc import Volc
    v=Volc(f'{PT}/dumpc/i2.0/{sc}'); lo=v.G[2,:3]; out=[]
    for c in res['row']:
        x,y,z=c%18,c//18%18,c//324; P=d0.p-lo; m=(P[...,0]>=x)&(P[...,0]<x+1)&(P[...,2]>=z)&(P[...,2]<z+1)&(d0.n[...,1]>.9)&(d0.dist>0)
        h=np.median(d0.hdr[m],0); b=np.median(d0.base[m],0); f=lambda D: float(tone(np.array([h+b*D]),2**EV)[0]@LUM)
        out.append((f(0.02)-f(0.0))/0.02)
    return np.array(out)
for sc in ('w30','cabin','orbitcabin'):
    try: r=json.load(open(f'{PT}/turn-{sc}.json'))
    except Exception as e: print(sc,'missing'); continue
    tr=np.array(r['traced_row']); print(f'\n== {sc}: traced up lobe of the row', tr.round(4))
    lv=levels_per(sc,r) if sc=='w30' else None
    if lv is not None: print('   levels of 255 per 0.01 of E/pi at each row cell, at 2.680 stops:',(lv*.01).round(2))
    tp=np.array(r['traced_patch']).reshape(-1,3)
    def steps(a): a=np.asarray(a).reshape(-1,3); return max(np.abs(np.diff(a,axis=0)).max(),np.abs(np.diff(a,axis=1)).max())
    def rel(a): a=np.asarray(a).reshape(-1,3); m=(a[:-1]+a[1:])/2; return (np.abs(np.diff(a,axis=0))/np.maximum(m,1e-6)).max()
    print(f'   traced patch: largest step between neighbors {steps(tp):.4f} ({rel(tp):.2f} of their mean along the row)')
    for k in ('1','2','3'):
        if k not in r: continue
        q=r[k]; s=np.array(q['settled_row']); sp=np.array(q['space_row']); spr=np.array(q['space_raw_row'])
        print(f'   k={k} ({min(q["NP"])} to {max(q["NP"])} parts per cone)')
        print('      share of traced, time (settled):  ',(s/tr).round(2))
        print('      share of traced, space, filtered:',(sp/tr).round(2),' unfiltered',(spr/tr).round(2))
        es=np.array(q['ease_max_step_row']); 
        print('      time with the ease alone: largest change per draw, share of the settled cell',(es/np.maximum(s,1e-9)).round(3),' range over the turns',(np.array(q['ease_range_row'])/np.maximum(s,1e-9)).round(2))
        if lv is not None: print('         as levels of 255 at the walk exposure',(es*lv).round(2))
        print(f'      pattern: largest step between neighbors on the floor patch: time {steps(q["settled_patch"]):.4f}, space filtered {steps(q["space_patch"]):.4f}, space unfiltered {steps(q["space_raw_patch"]):.4f}, C filtered {steps(q["time_filtered_patch"]):.4f}')
        print(f'         along the row, over the pair mean: time {rel(q["settled_patch"]):.2f}, space filtered {rel(q["space_patch"]):.2f}, space unfiltered {rel(q["space_raw_patch"]):.2f}')
        if lv is not None: print('         largest step as levels at the walk exposure (row cells scale): time %.1f, space %.1f, traced %.1f'%(steps(q["settled_patch"])*lv.mean(),steps(q["space_patch"])*lv.mean(),steps(tp)*lv.mean()))
