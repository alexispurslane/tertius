# box/msweep.sh <tree> <tag> <sigmas list>: main's whole doorway test list at phases 0 to 2, and its side edge test at
# phases 3 and 4, at each spreadSigmas ("-" for a tree without the override).
E="-method *ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo"
for s in $3; do
  if [ "$s" = "-" ]; then unset TERTIUS_SPREAD_SIGMAS; n=base; else export TERTIUS_SPREAD_SIGMAS=$s; n=s$s; fi
  bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/r281D2-$1 mf-$2-$n "0 1 2"
  bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/r281D2-$1 mfe-$2-$n "3 4" $E
done
echo "$2 msweep done"
