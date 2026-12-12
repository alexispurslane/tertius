#!/usr/bin/env bash
# dump.sh <tree> <outdir> [roughness255 list] [frame] [settle]: runs Probe268PathTraceDump under the shared GPU lock.
# Run it inside the dev shell (d2.sh does). The tree must hold GlossyFloorResearchDump.cs and dump.patch, built Checked.
set -u
tree=$1; out=$2; rough=${3:-26,51}; frame=${4:-100}; settle=${5:-256}
cd "$tree"
mkdir -p "$out"
P268_SCENE=${P268_SCENE:-1} P268_DUMP=$out P268_ROUGHNESS255=$rough P268_FRAME=$frame P268_SETTLE=$settle \
  bash tools/gpu-lock.sh --shared "$out/lock.log" \
  tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests \
  -method "Tertius.Rendering.Tests.GlossyFloorRenderTests.Probe268PathTraceDump" -parallel none > "$out/run.log" 2>&1
echo "exit $?" >> "$out/run.log"
