"""Research tool code of #47's layer-rule trial: one table of every measured value, by run folder. A value is a line of
a run's report.txt (VolumeTestReport) or the 'but found' value of a test's first forced check in its lock.log.
usage: table.py <label=folder> ...  (folders hold report.txt and lock.log)"""
import re
import sys

runs = [a.split("=", 1) for a in sys.argv[1:]]
values = {}
order = []


def put(key, label, value):
    if key not in values:
        values[key] = {}
        order.append(key)
    values[key][label] = value


for label, folder in runs:
    try:
        for line in open(f"{folder}/report.txt"):
            line = line.strip()
            if line:
                put(line.split(":", 1)[0] if ":" in line else line, label, line.split(":", 1)[1].strip() if ":" in line else "")
    except FileNotFoundError:
        pass
    try:
        text = open(f"{folder}/lock.log", errors="replace").read()
    except FileNotFoundError:
        continue
    for m in re.finditer(r"^failed Tertius\.Rendering\.Tests\.(\S+?)(\(.*?\))? \(\d[^\n]*\)\n(?:\s+from [^\n]*\n)?\s+Expected [^\n]*?but found ([-0-9.eE+]+)", text, re.M):
        put(f"{m[1]}{m[2] or ''}", label, m[3])
labels = [l for l, _ in runs]
print("| Value | " + " | ".join(labels) + " |")
print("|---" * (len(labels) + 1) + "|")
for key in order:
    row = values[key]
    print(f"| {key} | " + " | ".join(row.get(l, "") for l in labels) + " |")
