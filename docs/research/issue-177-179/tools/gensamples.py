# gensamples.py <out glsl> <still w> <still h> x,y ... (pixels of the still)
import sys
out, W, H = sys.argv[1], sys.argv[2], sys.argv[3]
pts = [tuple(map(int, p.split(','))) for p in sys.argv[4:]]
with open(out, 'w') as f:
    f.write('// RESEARCH (#177, #179), never for merge: generated sample pixels, in pixels of a still of StillSize.\n')
    f.write(f'const int Samples = {len(pts)};\nconst vec2 StillSize = vec2({W}, {H});\n')
    f.write('const vec2 SamplePixel[Samples] = vec2[](' + ', '.join(f'vec2({x}, {y})' for x, y in pts) + ');\n')
