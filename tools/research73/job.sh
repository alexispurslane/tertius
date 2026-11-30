#!/usr/bin/env bash
# RESEARCH tool code of #73, never for merge: the dump job on a GPU worker, run in the job's work folder, where the tree
# of research/issue-73-dump is the folder `hook`.
#   bash hook/tools/research73/job.sh <transfer code>
# 1. It receives the cooked Blue Danube models from the Mac (runpodctl, the code of one send) and stops unless the
#    shuttle is the fixed one (sha256 5fa69fb0be66...).
# 2. It builds the demo and runs tools/research73/dump73.json: the corridor walk's ticks to tick 1256, a capture, one
#    tick, a capture, with the volume dumped after both (the research hook's arrays included). On the worker these two
#    ticks put the camera where the Mac's walk frames 126 and 127 have it (the simulations of the two machines differ).
# 3. It packs each dump with reduce.py and keeps the pose dumps, a JPEG of each frame and the logs' tails in out/.
# 4. If the job holds a tree `main`, it builds it, runs the same script without the dump, and compares its two frames
#    with the hook's pixel by pixel (out/main-check.txt).
set -euo pipefail
work=$PWD
out=$work/out
mkdir -p "$out"
stamp() { echo "STAMP $1 $(date +%s)" | tee -a "$out/stamps.txt"; }
stamp start
nvidia-smi --query-gpu=name,driver_version --format=csv > "$out/hardware.txt" 2>&1 || true
# DUMP73_RECEIVED=1 (the Mac check only): the archive already lies in x/, so nothing is received.
[ -n "${DUMP73_RECEIVED:-}" ] || runpodctl="$(nix build --no-link --print-out-paths \
    'github:NixOS/nixpkgs/d5cc6833999746cffdfe0598f7bc801a57b887a9#runpodctl' 2> "$out/runpodctl.log")/bin/runpodctl"
stamp runpodctl
mkdir -p "$work/x"
[ -n "${DUMP73_RECEIVED:-}" ] || (cd "$work/x" && timeout 300 "$runpodctl" receive "$1") > "$out/receive.log" 2>&1 || {
    tail -20 "$out/receive.log" >&2
    exit 3
}
stamp received
assets=$work/content/tertius.demo/bin/assets
mkdir -p "$assets"
tar -xzf "$work/x/blue-danube.tgz" -C "$assets"
shuttle=$(sha256sum "$assets/blue-danube/lunar-shuttle/lunarshuttle.model/model.glb" | cut -c1-64)
echo "shuttle sha256: $shuttle" | tee "$out/shuttle.txt"
if [ "$shuttle" != 5fa69fb0be669664d2f0986700c027d176c7bde524ae643df9d3c2a7122331d5 ]; then
    echo "the shuttle is not the fixed one" >&2
    exit 5
fi
stamp checked
cd "$work/hook"
echo "commit $(git rev-parse HEAD 2> /dev/null || echo unknown)" >> "$out/hardware.txt"
dotnet build src/Tertius.Demo -c Release -nologo -v:q > "$out/build.log" 2>&1 || {
    tail -20 "$out/build.log" >&2
    exit 4
}
stamp built
mkdir -p "$work/dump"
TERTIUS_CONTENT_ROOT=$work/content TERTIUS_DEBUG_VOLUME_FRAMES=1-2 TERTIUS_DEBUG_VOLUME_DUMP=$work/dump/v \
    src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script tools/research73/dump73.json --headless \
    --out "$work/dump/run" --exposure 2.4775 > "$out/render.log" 2>&1 || {
    tail -30 "$out/render.log" >&2
    exit 6
}
stamp rendered
tail -40 "$out/render.log" > "$out/render-tail.txt"
python3 -I tools/research73/reduce.py "$work/dump/v-1" "$out/frame-1256.npz"
python3 -I tools/research73/reduce.py "$work/dump/v-2" "$out/frame-1257.npz"
cp "$work/dump/run/p01256.json" "$work/dump/run/p01257.json" "$out/"
python3 -I -c "
import sys
from PIL import Image
for name in ('f1256', 'f1257'):
    Image.open(f'{sys.argv[1]}/{name}.png').convert('RGB').save(f'{sys.argv[2]}/{name}.jpg', quality=88)
" "$work/dump/run" "$out"
if [ -d "$work/main" ]; then
    cd "$work/main"
    dotnet build src/Tertius.Demo -c Release -nologo -v:q > "$out/main-build.log" 2>&1 || {
        tail -20 "$out/main-build.log" >&2
        exit 7
    }
    TERTIUS_CONTENT_ROOT=$work/content src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo \
        --script "$work/hook/tools/research73/dump73.json" --headless --out "$work/main-run" --exposure 2.4775 \
        > "$out/main-render.log" 2>&1 || {
        tail -30 "$out/main-render.log" >&2
        exit 8
    }
    python3 -I -c "
import sys
import numpy as np
from PIL import Image
for name in ('f1256', 'f1257'):
    a = np.asarray(Image.open(f'{sys.argv[1]}/{name}.png')).astype(int)
    b = np.asarray(Image.open(f'{sys.argv[2]}/{name}.png')).astype(int)
    print(name, 'hook minus main: largest', np.abs(a - b).max(), 'mean', np.abs(a - b).mean())
" "$work/dump/run" "$work/main-run" | tee "$out/main-check.txt"
    stamp main
fi
stamp end
ls -la "$out"
