import sys
exec(open("tools/readerlib.py").read())
LINKS = int(meta[12]) // 4
target = bucket(level, np.array([int(v) for v in sys.argv[3:6]]), int(sys.argv[6]))
L = W[LINKS: LINKS + 4 * 14024 * 27].reshape(14024, 27, 4)
for cell in range(first(level), first(level) + sideOf(level) ** 3):
    for slot in range(27):
        w = L[cell, slot]; shows = (int(w[0]) >> 16) & 3
        for i in range(shows):
            b = int(w[i + 1]) & 131071; seen = (int(w[i + 1]) >> 17) / 32767
            if b == target:
                local = cell - first(level); s = sideOf(level)
                c = (local % s, local // s % s, local // (s * s)); off = (slot % 3 - 1, slot // 3 % 3 - 1, slot // 9 - 1)
                print(f"link into cell {c} from offset {off}: seen {seen:.3f}, pass {(int(w[0]) & 65535) / 65535:.3f}")
