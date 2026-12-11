# same.py <work folder>: per still, the share of pixels that differ from the base by over 2 levels, the mean change and the largest, in display levels of luma
import sys,numpy as np; from PIL import Image
S=sys.argv[1]; L=[.2126,.7152,.0722]; g=lambda n:np.asarray(Image.open(f'{S}/st/{n}.png').convert('RGB'),float)@L
for s in 'deck cabin orbitcabin handoff540 hallway crowd walk30'.split():
    b=g(s+'-volume')
    for v in ('map','map-scaled','map-darkened','dark0.4','dark0.3'):
        try: d=g(f'{s}-{v}')-b
        except FileNotFoundError: continue
        print(f'{s:11s} {v:13s} changed {100*(abs(d)>2).mean():5.1f}% mean {d.mean():+6.2f} largest {abs(d).max():6.1f}')
