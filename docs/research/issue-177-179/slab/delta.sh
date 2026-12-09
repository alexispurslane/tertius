#!/usr/bin/env bash
# delta.sh <denominator>...: blind maps of the slab tree with PlaneSlab = 1/<denominator>.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-94b07612-22233faf52bdeb46/122c4d11-f381-4ec7-8c7a-c6d30c26dc5f/scratchpad
T=/home/alexis/.t3/worktrees/tertius/r177-slab
for d in "$@"; do
  sed -i -E "s|^const float PlaneSlab = .*;|const float PlaneSlab = $d;|" $T/src/Tertius.Rendering/Shaders/volume.glsl
  grep "^const float PlaneSlab" $T/src/Tertius.Rendering/Shaders/volume.glsl
  bash $S/maps.sh $T s$(echo $d | tr -d ". /")
done
