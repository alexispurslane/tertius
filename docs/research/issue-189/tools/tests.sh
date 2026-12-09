#!/usr/bin/env bash
# Tool code (#189): runs the Rendering tests that #188 gave the outer fade's exceptions, on the base and under variant D,
# each under the shared GPU lock. Usage: tests.sh <tree> <outdir>
tree=$1; out=$2; mkdir -p $out; cd $tree
run() {
  name=$1; envs=$2; shift 2
  bash tools/gpu-lock.sh --shared $out/$name.lock.log env $envs nix develop --command bash -c "dotnet test --project tests/Tertius.Rendering.Tests -c Checked --no-build -- $*" > $out/$name.log 2>&1
  echo $? > $out/$name.exit
}
for v in "base:X=0" "D:TERTIUS_FAR_NO_FADE=1" "Dnokeep:TERTIUS_FAR_NO_FADE=1 TERTIUS_FAR_NO_KEEP=1" "nokeep:TERTIUS_FAR_NO_KEEP=1"; do
  n=${v%%:*}; e=${v#*:}
  run $n-edge "$e" --filter-class Tertius.Rendering.Tests.LightVolumeOuterEdgeTests
  run $n-snap75 "$e" --filter-method '*TheSkyThroughWallsInTheOuterGridsLastCell*'
  run $n-snapD "$e" --filter-method '*ResearchTheSkyStaysOut*'
  run $n-turned "$e" --filter-method '*AWallTurnedAgainstTheGrid*'
done
run D-suite "TERTIUS_FAR_NO_FADE=1" --filter-not-class Tertius.Rendering.Tests.ClosedRoomFarLightResearch
