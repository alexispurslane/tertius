#!/usr/bin/env bash
# guards.sh <glsl expr> <C# expr> <tag>...: the light volume tests with the slab set in the shader and the C# copy.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-94b07612-22233faf52bdeb46/122c4d11-f381-4ec7-8c7a-c6d30c26dc5f/scratchpad
cd /home/alexis/.t3/worktrees/tertius/t3-94b07612-22233faf52bdeb46
while [ $# -ge 3 ]; do
  g=$1; c=$2; tag=$3; shift 3
  sed -i -E "s|^const float PlaneSlab = .*;|const float PlaneSlab = $g;|" src/Tertius.Rendering/Shaders/volume.glsl
  sed -i -E "s|public const float Slab = .*;|public const float Slab = $c;|" tests/Tertius.Rendering.Tests/VolumePlanes.cs
  dotnet build tests/Tertius.Rendering.Tests -c Checked -nologo -v:q > $S/ds/g-$tag-build.log 2>&1 || { echo "build $tag failed"; continue; }
  rm -f $S/ds/g-$tag-vr.txt
  TERTIUS_VOLUME_REPORT=$S/ds/g-$tag-vr.txt bash tools/gpu-lock.sh --shared $S/ds/g-$tag.log bash tools/test-run.sh tests/Tertius.Rendering.Tests Checked --filter-class '*LightVolume*' > /dev/null 2>&1
  echo "== $tag"; grep -E "^failed " $S/ds/g-$tag.log; grep -E "^\s*(failed|succeeded):" $S/ds/g-$tag.log | head -2
done
