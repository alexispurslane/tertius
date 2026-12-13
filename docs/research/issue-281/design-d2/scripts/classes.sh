# classes.sh <tree> <tag>: the reflection-related test classes of the tree through the parallel runner (shared GPU lock).
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2
cd $1; rm -rf $O/classes-$2
python3 -I tools/parallel_tests.py tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests --out $O/classes-$2 \
  --class '*.GlossyFloorRenderTests' --class '*.RoughReflectionEdgeTests' --class '*.ScreenProbeRenderTests' \
  --class '*.ScreenTrace*' --class '*.Reflection*' --class '*.UniformSkyReflectionTests' --class '*.BrightOpeningReflectionTests' > $O/classes-$2.log 2>&1
echo "$2 classes exit $?" >> $O/status.txt
