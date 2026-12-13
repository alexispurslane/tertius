# curve.sh: the walk's dark shards, the fringe mottle and the foot grain at 32, 16, 8 and 4 footprint rays, phases 0 to 2,
# in the fixed byte order (the head, 85bfadb61) and the old one (r281D2-y-oldmap).
M="-method *ASmoothFloorsWalkedReflectionHoldsNoDarkShards -method *ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid -method *AGlossyFloorsDoorwayFootGrainsNoMoreThan*"
for n in 32 16 8 4; do
  TERTIUS_FOOTPRINT_RAYS=$n bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/t3-61cd857c-3c0c51334e9d7f0e cn$n "0 1 2" $M
  TERTIUS_FOOTPRINT_RAYS=$n bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/r281D2-y-oldmap co$n "0 1 2" $M
done
