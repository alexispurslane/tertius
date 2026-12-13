# box/sweep.sh <tree> <tag> <sigmas list> <phases> [edge phases]: the doorway measures of the box fix at each spreadSigmas.
t=$1; tag=$2; ph=$4; eph=${5:-$4}
M="-method *ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid -method *ASmoothFloorsWalkedReflectionHoldsNoDarkShards -method *AGlossyFloorsDoorwayFootGrainsNoMoreThan*"
E="-method *ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo"
for s in $3; do
  TERTIUS_SPREAD_SIGMAS=$s bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/r281D2-$t bx-$tag-s$s "$ph" $M
  TERTIUS_SPREAD_SIGMAS=$s bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/r281D2-$t bxe-$tag-s$s "$eph" $E
done
echo "$tag sweep done"
