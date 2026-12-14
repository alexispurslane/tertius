#!/usr/bin/env bash
# Cache off, one uniform ray per cell (no steering, no guiding), filter passes 0: the probe view and the raw cells of frame 23.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-7201d491-618d282af5095afe/d1389768-df38-44b2-bd66-2a042d086978/scratchpad/248
cd /home/alexis/.t3/worktrees/tertius/triage-248-dump
bash /home/alexis/Development/tertius/tools/gpu-lock.sh --shared $S/take-uni.log \
  nix develop --command bash -c "TERTIUS_PROBE_VIEW=1 TERTIUS_PROBE_CACHE=0 TERTIUS_PROBE_STEERING=0 TERTIUS_PROBE_GUIDING=0 TERTIUS_PROBE_FILTER_PASSES=0 TERTIUS_DUMP_VOLUME=$S/dump2 TERTIUS_DUMP_RAW_FRAMES=23 dotnet run --project src/Tertius.Demo -c Release --no-build -- --script $S/orbit-200.json --headless --out $S/take-uni --exposure -1.6 --in-flight 1 --bloom off" > $S/take-uni.out 2>&1
echo "uni $?" >> $S/uni.exit
