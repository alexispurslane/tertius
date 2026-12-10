# The near part of the up lobe split by the second surface's place, against the engine with and without its border light.
from vol import *
import vol
sc=sys.argv[1]; env={'SUNFAR':'1'} if sc=='orbitcabin' else {}; v=Vol(sc); L=2
class Z(Vol): pass
import common
PT0=vol.PT; vol.PT=f'{PT0}/nob'; vz=Vol(sc) if os.path.exists(f'{PT0}/nob/dump/{sc}/volume-023.bin') else None; vol.PT=PT0
cells=np.array(dict(orbitcabin=[2078,1754,1430,1105,781],w30=[2078,1754,1430,1106,782],cabin=[3698,4022,4346,4670,4994,5318])[sc]); P3=v.point(L,cells)
t=trace(sc,'split',np.concatenate([P3,np.repeat([[0,1.,0]],len(P3),0)],1),'a8',4000000,**env).reshape(-1,5)
for i,c in enumerate(cells):
    f=v.fieldAt(L,np.array([c]))[0]; lobe=v.filtered[FIRST[L]+c,2,:3]@LUM; far=(f[:,3]*(v.border[:,2,:3]@LUM)).sum(); z=vz.filtered[FIRST[L]+c,2,:3]@LUM if vz else np.nan; near=lobe-far
    print(f'{sc} {np.abs(P3[i]).max():.1f} m | light that starts and stays inside: engine {z:.5f} traced {t[i,0]+t[i,2]:.5f} ratio {z/(t[i,0]+t[i,2]):.2f} | outside, then one surface inside: engine {near-z:.5f} traced {t[i,3]:.5f} ratio {(near-z)/t[i,3]:.2f} | straight from outside: engine {far:.5f} traced {t[i,1]:.5f} (+{t[i,4]:.5f} of two) ratio {far/(t[i,1]+t[i,4]):.2f}')
