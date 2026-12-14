#!/usr/bin/env bash
# Default probes (steering, guiding), cache off and on: probe view PNGs and the probes' per-pixel irradiance of 27 frames.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-7201d491-618d282af5095afe/d1389768-df38-44b2-bd66-2a042d086978/scratchpad/248
cd /home/alexis/.t3/worktrees/tertius/triage-248-dump
FR=$(seq -s, 40 6 196)
for c in 0 1; do
  mkdir -p $S/dump4-$c $S/take-def$c
  bash /home/alexis/Development/tertius/tools/gpu-lock.sh --shared $S/take-def$c.log \
    nix develop --command bash -c "TERTIUS_PROBE_VIEW=1 TERTIUS_PROBE_CACHE=$c TERTIUS_DUMP_PROBES_ONLY=1 TERTIUS_DUMP_VOLUME=$S/dump4-$c TERTIUS_DUMP_RAW_FRAMES=$FR dotnet run --project src/Tertius.Demo -c Release --no-build -- --script $S/orbit-200.json --headless --out $S/take-def$c --exposure -1.6 --in-flight 1 --bloom off" > $S/take-def$c.out 2>&1
  echo "def$c $?" >> $S/def.exit
done
