# curve2.sh: the curve's tests at 28, 24 and 20 footprint rays on the head build, phases 0 to 2.
M="-method *ASmoothFloorsWalkedReflectionHoldsNoDarkShards -method *ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid -method *AGlossyFloorsDoorwayFootGrainsNoMoreThan*"
bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/build.sh /home/alexis/.t3/worktrees/tertius/t3-61cd857c-3c0c51334e9d7f0e head2 || exit 1
for n in 28 24 20; do TERTIUS_FOOTPRINT_RAYS=$n bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/t3-61cd857c-3c0c51334e9d7f0e cn$n "0 1 2" $M; done
