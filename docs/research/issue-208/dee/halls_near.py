# halls_near.py: halls_dee.py on hall30 only, with the border table read at the nearest entered place (no bilinear blend), to
# find whether DX's leak comes from blending a place inside the slab with one outside it.
import sys
s = open('halls_dee.py').read()
s = s.replace("        for di, wi in ((0, 1 - (fu - i0)), (1, fu - i0)):\n            for dj, wj in ((0, 1 - (fv - j0)), (1, fv - j0)):",
              "        for di, wi in ((0, float(fu - i0 < .5)), (1, float(fu - i0 >= .5))):\n            for dj, wj in ((0, float(fv - j0 < .5)), (1, float(fv - j0 >= .5))):")
assert 'float(fu - i0 < .5)' in s
sys.argv_halls = ('hall30',); exec(s)
