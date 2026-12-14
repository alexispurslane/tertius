#!/usr/bin/env bash
# Takes of the orbit cabin's probe view on main: cache on, cache off, 560 frozen frames each.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-7201d491-618d282af5095afe/d1389768-df38-44b2-bd66-2a042d086978/scratchpad/248
W=/home/alexis/.t3/worktrees/tertius/triage-248
cd $W
for v in on off; do
  mkdir -p $S/take-$v
  bash /home/alexis/Development/tertius/tools/gpu-lock.sh --shared $S/take-$v.log \
    nix develop --command bash -c "TERTIUS_PROBE_VIEW=1 TERTIUS_PROBE_CACHE=$([ $v = on ] && echo 1 || echo 0) dotnet run --project src/Tertius.Demo -c Release --no-build -- --script $S/orbit-long.json --headless --out $S/take-$v --exposure -1.6 --in-flight 1 --bloom off" > $S/take-$v.out 2>&1
  echo "$v $?" >> $S/takes.exit
done
echo done >> $S/takes.exit
