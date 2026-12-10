# The up lobes of the floor row's cells by the number of sweeps' passes: 1 (direct light of the sending surface), 2 (today), 3 and 8.
from vol import *
import vol
PT0=vol.PT
for sc,cells in dict(orbitcabin=[2078,1754,1430,1105],w30=[2078,1754,1430,1106],cabin=[3698,4022,4346,4670]).items():
    o=[]
    for d in ('p1','.','p3','p8'):
        vol.PT=f'{PT0}/{d}'
        o.append((Vol(sc).filtered[FIRST[2]+np.array(cells),2,:3]@LUM).mean() if os.path.exists(f'{vol.PT}/dump/{sc}/volume-023.bin') else np.nan)
    print(sc,'mean up lobe with 1, 2, 3, 8 passes',np.round(o,5))
