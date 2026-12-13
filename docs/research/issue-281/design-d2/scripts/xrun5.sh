# xrun5.sh <variant>...: a worktree r281D2-z-<variant> from 79789ce91 with xp5.pl's edit, a build, and the mottle, side
# edge and walk shard tests over phases 0 to 2 into rep-z-<variant>-p<k>.txt. "base" takes no edit.
M="-method *ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid -method *ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo -method *ASmoothFloorsWalkedReflectionHoldsNoDarkShards"
for x in "$@"; do
  T=/home/alexis/.t3/worktrees/tertius/r281D2-z-$x
  if [ ! -d $T ]; then git -C /home/alexis/.t3/worktrees/tertius/t3-61cd857c-3c0c51334e9d7f0e worktree add --detach $T 79789ce91 > /dev/null 2>&1; git -C $T config --worktree core.hooksPath /dev/null; [ $x = base ] || perl /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/xp5.pl $x $T/src/Tertius.Rendering/Shaders/screen_trace.glsl || exit 1; fi
  bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/build.sh $T z-$x; grep -q "exit 0" /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/logs/build-z-$x.log || { echo "z-$x BUILD FAIL" >> /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/status.txt; continue; }
  bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh $T z-$x "0 1 2" $M
done
