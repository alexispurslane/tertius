#!/usr/bin/env bash
# usage: values.sh <name> <main|trial>: the five test files with every range check forced to fail, so each prints its value.
set -u
root=/Users/alexispurslane/.t3/worktrees/tertius/t3-b67add1f-0dc50d255c9044c2; cd "$root"; out=$root/captures/issue47/trial/$1; mkdir -p "$out"
shader=src/Tertius.Rendering/Shaders/volume_source.comp
if [ "$2" = main ]; then git show HEAD:$shader > $shader; else /bin/cp -f captures/issue47/trial/volume_source.trial.comp $shader; fi
{ echo "tree: $root"; echo "commit: $(git rev-parse HEAD)"; echo "shader: $2 ($(shasum -a 256 $shader | cut -c1-12))"; uptime; } > "$out/run.txt"
dotnet build tests/Tertius.Rendering.Tests -c Release -p:EnforceCodeStyleInBuild=false > "$out/build.log" 2>&1 || { echo build failed; exit 1; }
bash tools/gpu-lock.sh "$out/lock.log" dotnet test --project tests/Tertius.Rendering.Tests -c Release --no-build -- \
  --filter-class '*LightVolumeRenderTests' --filter-class '*LightVolumeRestraintTests' --filter-class '*LightVolumeInheritanceTests' --filter-class '*VolumeSourceRadianceTests' --filter-class '*VolumeSurfaceReadTests' > /dev/null 2>&1
/bin/cp -f captures/issue47/trial/volume_source.trial.comp $shader
