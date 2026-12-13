# yrun.sh: round 4 (#281 D2). The base (fdd126e29), K (the balanced mask for the core draw only, packed in ba) and A
# (the balanced mask for every user): mottle, shards and foot over phases 0 to 2, the side edges over phases 0 to 4.
M="-method *ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid -method *ASmoothFloorsWalkedReflectionHoldsNoDarkShards -method *AGlossyFloorsDoorwayFootGrainsNoMoreThan*"
E="-method *ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo"
TERTIUS_STBN_MASK=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/bal/packed.bin bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/build.sh /home/alexis/.t3/worktrees/tertius/r281D2-z-b y-K
grep -q "exit 0" /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/logs/build-y-K.log || { echo "y-K BUILD FAIL"; exit 1; }
for x in base:z-base K:z-b A:z-c; do
  t=${x%%:*}; d=/home/alexis/.t3/worktrees/tertius/r281D2-${x#*:}
  bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh $d y-$t "0 1 2" $M
  bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh $d ye-$t "0 1 2 3 4" $E
done
echo yrun done
