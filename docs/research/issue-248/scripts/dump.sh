#!/usr/bin/env bash
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-7201d491-618d282af5095afe/d1389768-df38-44b2-bd66-2a042d086978/scratchpad/248
W=/home/alexis/.t3/worktrees/tertius/triage-248-dump
cd $W
nix develop --command bash -c "g++ -O3 -ffast-math -fno-finite-math-only -std=c++20 -pthread -o $S/pt8/pt docs/research/issue-242/scripts/pt.cpp" > $S/pt-build.log 2>&1
echo "pt $?" >> $S/dump.exit
bash /home/alexis/Development/tertius/tools/gpu-lock.sh --shared $S/take-dump.log \
  nix develop --command bash -c "TERTIUS_DUMP_VOLUME=$S/pt8/dump/orbitcabin TERTIUS_DUMP_RAW_FRAMES=23 TERTIUS_DUMP_SCENE=1 dotnet run --project src/Tertius.Demo -c Release --no-build -- --script docs/research/issue-242/scripts/orbitcabin.json --headless --out $S/take-dump --exposure 0 --in-flight 1" > $S/take-dump.out 2>&1
echo "dump $?" >> $S/dump.exit
