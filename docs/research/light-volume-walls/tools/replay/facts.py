import sys
exec(open("tools/readerlib.py").read())
PF = int(meta[13]) // 4
eye = np.array([float(v) for v in meta[0:3]]); g = F[4 * level: 4 * level + 4]; corner = eye + g[:3]; cw = g[3]
s = sideOf(level); n = 0
for z in range(s):
    for y in range(s):
        for x in range(s):
            c = np.array([x, y, z]); cell = first(level) + cellIndex(level, c); facts = int(W[PF + cell])
            for side in range(6):
                pl = plate(level, c, side)
                if pl is None: continue
                red = plate_red(pl)
                if red <= 0: continue
                sees = facts >> side & 1; shown = facts >> (8 + side) & 1
                wp = corner + (c + pl["p"]) * cw
                print(f"cell {tuple(c)} side {side} world {wp.round(3)} area {pl['area'].round(3)} red {red:.3g} sees {sees} shown {shown}")
