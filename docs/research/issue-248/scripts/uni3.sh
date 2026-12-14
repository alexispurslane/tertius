#!/usr/bin/env bash
# Cache off, one uniform ray per cell (no steering, no guiding), filter passes 0: the probe view and the raw cells of frame 23.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-7201d491-618d282af5095afe/d1389768-df38-44b2-bd66-2a042d086978/scratchpad/248
cd /home/alexis/.t3/worktrees/tertius/triage-248-dump
bash /home/alexis/Development/tertius/tools/gpu-lock.sh --shared $S/take-uni3.log \
  nix develop --command bash -c "TERTIUS_PROBE_VIEW=1 TERTIUS_PROBE_CACHE=0 TERTIUS_PROBE_STEERING=0 TERTIUS_PROBE_GUIDING=0 TERTIUS_PROBE_FILTER_PASSES=0 TERTIUS_DUMP_PROBES_ONLY=1 TERTIUS_DUMP_VOLUME=$S/dump3 TERTIUS_DUMP_RAW_FRAMES=40,42,44,46,48,50,52,54,56,58,60,62,64,66,68,70,72,74,76,78,80,82,84,86,88,90,92,94,96,98,100,102,104,106,108,110,112,114,116,118,120,122,124,126,128,130,132,134,136,138,140,142,144,146,148,150,152,154,156,158,160,162,164,166,168,170,172,174,176,178,180,182,184,186,188,190,192,194,196,198 dotnet run --project src/Tertius.Demo -c Release --no-build -- --script $S/orbit-200.json --headless --out $S/take-uni3 --exposure -1.6 --in-flight 1 --bloom off" > $S/take-uni3.out 2>&1
echo "uni3 $?" >> $S/uni3.exit
