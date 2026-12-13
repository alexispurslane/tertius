# which.py <dll> <bin>...: which mask files' bytes the assembly embeds.
import sys
d = open(sys.argv[1], 'rb').read()
for f in sys.argv[2:]:
    b = open(f, 'rb').read()
    print(f.split('/')[-1], all(b[o:o + 256] in d for o in (4096, 1 << 20, len(b) - 512)))
