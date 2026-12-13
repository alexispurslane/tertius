# outs.py <dirA> <dirB>: each test's output lines in two parallel-runner folders, side by side where they differ.
import sys, glob, xml.etree.ElementTree as ET
def outs(d):
    r = {}
    for f in glob.glob(d + '/batch-*.xml'):
        for t in ET.parse(f).iter('test'):
            o = t.find('output')
            r[t.get('name')] = (t.get('result'), (o.text or '').strip() if o is not None else '')
    return r
a, b = outs(sys.argv[1]), outs(sys.argv[2])
same = 0
for n in sorted(set(a) | set(b)):
    x, y = a.get(n, ('-', '')), b.get(n, ('-', ''))
    if x == y:
        same += 1
        continue
    print('==', n.replace('Tertius.Rendering.Tests.', ''))
    print('  base:', x[0], x[1].replace('\n', ' | ')[:600])
    print('  new :', y[0], y[1].replace('\n', ' | ')[:600])
print(same, 'tests with equal output')
