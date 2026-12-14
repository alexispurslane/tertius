#!/usr/bin/env bash
# The cone trade's deck timing: main 874dc2a0d (cone reads) against point reads, 5 interleaved runs each, the GPU
# lock alone. It starts once both take runners are done and the 1-minute load stays under 6 for a minute.
R=/tmp/claude-1000/r248
D=/home/alexis/.t3/worktrees/tertius
until grep -q 'runner A stopped' $R/cone-takes.exit && grep -q "^done" $R/takes-b.exit && grep -q "^done" $R/takes-c.exit; do sleep 30; done
calm=0
while [ $calm -lt 4 ]; do
  l=$(cut -d' ' -f1 /proc/loadavg); if awk "BEGIN{exit !($l < 6)}"; then calm=$((calm+1)); else calm=0; fi; sleep 15
done
echo "start $(date) load $(cat /proc/loadavg)" > $R/ab.exit
cd $D/issue-248-earth-hit-light
AB_SKIP_BUILD=1 nix develop --command bash tools/ab-timing/ab_run.sh $R/ab $D/issue-248-earth-hit-light/docs/research/issue-256/scripts/deck.json 5 main=$D/r248-dump point=$D/r248-point > $R/ab.log 2>&1
echo "ab $?" >> $R/ab.exit
nix develop --command python3 tools/ab-timing/ab_report.py $R/ab --base main > $R/ab-report.txt 2>&1
echo "report $? $(date)" >> $R/ab.exit
