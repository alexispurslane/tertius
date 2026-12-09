#!/usr/bin/env bash
# room2.sh <tree> <outdir>: the closed-room research test of one tree under the shared GPU lock.
tree=$1; out=$2; mkdir -p $out; cd $tree
bash tools/gpu-lock.sh --shared $out/lock.log env TERTIUS_RESEARCH_OUT=$out nix develop --command bash -c 'dotnet test --project tests/Tertius.Rendering.Tests -c Checked --no-build -- --filter-class Tertius.Rendering.Tests.ClosedRoomFarLightResearch' > $out/run.log 2>&1
echo $? > $out/exit
