# ab3.sh: the deck A/Bs of round 2 on aleph, each with ab_run.sh of main 5b8c739aa, 6 interleaved runs, exclusive GPU lock.
#  probes: main, D2fix 042e68342, nocore (042e68342 without the integrate's core correction), with step timestamps.
#  skip:   main, head 85bfadb61, noskip (85bfadb61 without the 2.5 px reach skip), 32 footprint rays.
#  c16, c8, c4: main and head 85bfadb61 at that count.
set -u
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/ab3; AB=/home/alexis/.t3/worktrees/tertius/ab-281d2-main/tools/ab-timing
mkdir -p $O
DEMO_ARGS='--size 1920x1080 --video none --step-timestamps on' bash $AB/ab_run.sh $O/probes scripts/temporal-upscale-timing.json 6 main=/home/alexis/.t3/worktrees/tertius/ab-281d2-main D2fix=/home/alexis/.t3/worktrees/tertius/ab-281d2-D2fix nocore=/home/alexis/.t3/worktrees/tertius/ab-281d2-nocore > $O/probes.log 2>&1; echo "probes $?" >> $O/status.txt
TERTIUS_FOOTPRINT_RAYS=32 bash $AB/ab_run.sh $O/skip scripts/temporal-upscale-timing.json 6 main=/home/alexis/.t3/worktrees/tertius/ab-281d2-main head=/home/alexis/.t3/worktrees/tertius/ab-281d2-head noskip=/home/alexis/.t3/worktrees/tertius/ab-281d2-noskip > $O/skip.log 2>&1; echo "skip $?" >> $O/status.txt
for n in 16 8 4; do
  TERTIUS_FOOTPRINT_RAYS=$n AB_SKIP_BUILD=1 bash $AB/ab_run.sh $O/c$n scripts/temporal-upscale-timing.json 6 main=/home/alexis/.t3/worktrees/tertius/ab-281d2-main head=/home/alexis/.t3/worktrees/tertius/ab-281d2-head > $O/c$n.log 2>&1; echo "c$n $?" >> $O/status.txt
done
