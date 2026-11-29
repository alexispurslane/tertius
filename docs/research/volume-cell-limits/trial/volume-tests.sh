#!/usr/bin/env bash
# usage: volume-tests.sh <name> <main|trial>: all light-volume test classes and the copied wall scenes, under the GPU lock.
set -u
root=/Users/alexispurslane/.t3/worktrees/tertius/t3-b67add1f-0dc50d255c9044c2; cd "$root"; out=$root/captures/issue47/trial/$1; mkdir -p "$out"
shader=src/Tertius.Rendering/Shaders/volume_source.comp
if [ "$2" = main ]; then git show HEAD:$shader > $shader; else /bin/cp -f captures/issue47/trial/volume_source.trial.comp $shader; fi
{ echo "tree: $root"; echo "commit: $(git rev-parse HEAD)"; echo "shader: $2 ($(shasum -a 256 $shader | cut -c1-12))"; uptime; } > "$out/run.txt"
dotnet build tests/Tertius.Rendering.Tests -c Release > "$out/build.log" 2>&1 || { echo build failed; exit 1; }
/bin/rm -f "$out/report.txt"
TERTIUS_VOLUME_REPORT=$out/report.txt bash tools/gpu-lock.sh "$out/lock.log" dotnet test --project tests/Tertius.Rendering.Tests -c Release --no-build -- \
  --filter-class '*LightVolume*' --filter-class '*VolumeSourceRadianceTests' --filter-class '*VolumeSurfaceReadTests' --filter-class '*VolumeWallWashesOnMain' > /dev/null 2>&1
grep -E '^(failed|passed|skipped) |failed:|succeeded:|skipped:|total:' "$out/lock.log" > "$out/summary.txt"
/bin/cp -f captures/issue47/trial/volume_source.trial.comp $shader
