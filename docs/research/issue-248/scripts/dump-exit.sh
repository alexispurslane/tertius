#!/usr/bin/env bash
# The scene dump of frame 60 of the exit cabin (#256's script), main 874dc2a0d's demo (r248-dump), for pt's point and CONE reads.
R=/tmp/claude-1000/r248
D=/home/alexis/.t3/worktrees/tertius
cd $D/r248-dump
rm -rf $R/dump-exit $R/take-dump-exit; mkdir -p $R/dump-exit $R/take-dump-exit
bash tools/gpu-lock.sh --shared $R/dump-exit-lock.log \
  nix develop --command bash -c "TERTIUS_SCENE_DUMP=60:$R/dump-exit nice -n 10 ./src/Tertius.Demo/bin/publish/Tertius.Demo --script $D/issue-248-earth-hit-light/docs/research/issue-256/scripts/exit-cabin.json --headless --out $R/take-dump-exit" > $R/dump-exit.out 2>&1
echo "dump $?" > $R/dump-exit.exit
