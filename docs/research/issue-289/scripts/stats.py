# The reach of the borrowed rays from a take's log of TERTIUS_PROBE_BORROW_LOG=1: stats.py <log>...
# Each borrow-stats line holds the last frame's sums over the probes (screen_probe_trace.comp, RESEARCH 289): probes,
# cells above their surfaces, reached cells above, probes with a reached cell, borrowed rays, glossy probes, the count of
# probes by reached cells (0 to 8 or more), and the reached and above cells of the glossy probes.
import sys, numpy as np
for path in sys.argv[1:]:
    rows = np.array([[int(x) for x in l.split()[2:]] for l in open(path, errors='replace') if l.startswith('borrow-stats')],
                    float)
    if len(rows) == 0:
        print(path, 'no counts')
        continue
    s = rows[len(rows) // 4:].sum(0)  # the later three quarters of the frames, after the warm-up
    probes = s[0]
    print(path)
    print('  frames %d, probes per frame %.0f' % (len(rows), probes / len(rows[len(rows) // 4:])))
    print('  share of cells above reached, all probes %.4f, glossy probes %.4f' % (s[2] / s[1], s[15] / max(s[16], 1)))
    print('  reached cells per probe %.2f, glossy probes %.3f, probes with a reached cell %.3f' %
          (s[2] / probes, s[5] / probes, s[3] / probes))
    print('  borrowed rays per probe %.1f, per reached cell %.1f' % (s[4] / probes, s[4] / max(s[2], 1)))
    print('  probes by reached cells 0..8+: ' + ' '.join('%.3f' % (x / probes) for x in s[6:15]))
