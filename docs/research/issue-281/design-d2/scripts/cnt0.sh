# cnt0.sh: the fringe mottle and side edge tests with 0 and 32 footprint rays, in the fixed byte order (head tree) and the
# old one (r281D2-y-oldmap), phase 0.
M="-method *ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid -method *ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo"
bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/build.sh /home/alexis/.t3/worktrees/tertius/t3-61cd857c-3c0c51334e9d7f0e cnt && bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/build.sh /home/alexis/.t3/worktrees/tertius/r281D2-y-oldmap oldmap || exit 1
for n in 32 0; do
  TERTIUS_FOOTPRINT_RAYS=$n bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/t3-61cd857c-3c0c51334e9d7f0e new$n 0 $M
  TERTIUS_FOOTPRINT_RAYS=$n bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/r281D2-y-oldmap old$n 0 $M
done
