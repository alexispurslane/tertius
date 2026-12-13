# xrun6.sh: the side edge test over phases 0 to 4 (the test's new P300_PREROLL) in base, b, b2, c, a and b3, and b3's
# mottle and walk shards over phases 0 to 2.
E="-method *ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo"
M="-method *ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid -method *ASmoothFloorsWalkedReflectionHoldsNoDarkShards"
T=/home/alexis/.t3/worktrees/tertius/r281D2-z-b3; [ -d $T ] || { git -C /home/alexis/.t3/worktrees/tertius/t3-61cd857c-3c0c51334e9d7f0e worktree add --detach $T 79789ce91 > /dev/null 2>&1; git -C $T config --worktree core.hooksPath /dev/null; perl /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/xp5.pl b3 $T/src/Tertius.Rendering/Shaders/screen_trace.glsl || exit 1; }
for x in base b b2 c a b3; do
  T=/home/alexis/.t3/worktrees/tertius/r281D2-z-$x; cp /home/alexis/.t3/worktrees/tertius/t3-61cd857c-3c0c51334e9d7f0e/tests/Tertius.Rendering.Tests/GlossyFloorRenderTests.cs $T/tests/Tertius.Rendering.Tests/
  bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/build.sh $T z6-$x; grep -q "exit 0" /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/logs/build-z6-$x.log || { echo "z6-$x BUILD FAIL" >> /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/status.txt; continue; }
  bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh $T e-$x "0 1 2 3 4" $E
done
bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/r281D2-z-b3 z-b3 "0 1 2" $M
