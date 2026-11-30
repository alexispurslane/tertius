#!/usr/bin/env bash
# Tool code of #75: the one Linux timing job of the first STOP. It starts the cooked content's send in the background
# (the GC-rooted runpodctl, the archive xfer/blue-danube.tgz), reads the transfer code from the send's log, passes it
# only in the job's --run, waits for the job and stops the send. The code goes into no file that this script keeps.
# Trees: hook = research/issue-73-dump (the wrapper ab73b.sh), main 4ed3fea43, e18r = research/issue-75-e18r (the span
# variant at 16, 16, 18 cells with the sweep's cost repair). 6 rounds of the timing deck.
set -euo pipefail
R=/Users/alexispurslane/.t3/worktrees/tertius/t3-20d1e141-6091edeaaf0d45d2
W=$R/captures/issue73
log=$(mktemp)
(cd $W/xfer && $W/runpodctl-root/bin/runpodctl send blue-danube.tgz > "$log" 2>&1) &
send=$!
trap 'kill $send 2> /dev/null || true; rm -f "$log"' EXIT
for i in $(seq 1 60); do grep -q "code is:" "$log" && break; sleep 1; done
code=$(grep "code is:" "$log" | head -1 | awk '{print $3}')
[ -n "$code" ] || { echo "no transfer code" >&2; exit 2; }
cd $R
python3 -I tools/runpod/gpu_job.py submit --agent issue-75 \
    --tree hook=research/issue-73-dump --tree main=4ed3fea43 \
    --tree e18r=research/issue-75-e18r \
    --run "bash hook/tools/research73/ab73b.sh $code 6 none main e18r" \
    --output 'out/*/run-*/gpu-timings.json' --output 'out/stamps.txt' --output 'out/shuttle.txt' \
    --output 'out/hardware.txt' --output 'out/clocks.csv' --timeout 900 --out $W/job-ab75c
