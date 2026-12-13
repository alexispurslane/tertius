# pack.py <main.bin> <core.bin> <out.bin>: one RGBA8 texel per texel, (main radial, main angle, core radial, core angle).
import sys
a = open(sys.argv[1], 'rb').read(); b = open(sys.argv[2], 'rb').read()
assert len(a) == len(b) == 1024 * 1024 * 2
out = bytearray(len(a) * 2)
out[0::4] = a[0::2]; out[1::4] = a[1::2]; out[2::4] = b[0::2]; out[3::4] = b[1::2]
open(sys.argv[3], 'wb').write(out)
