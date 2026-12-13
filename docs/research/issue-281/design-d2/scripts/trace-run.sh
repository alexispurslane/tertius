# t/run.sh: the clamp trace at the side edge (R281T.cs) on the base and the balanced mask, phases 0 and 1, frames 80 to 100.
for x in base:z-base K:z-b; do
  t=${x%%:*}; d=/home/alexis/.t3/worktrees/tertius/r281D2-${x#*:}
  for p in 0; do
    (cd $d && P300_PREROLL=$p TERTIUS_REFLECTION_HISTORY_AGREEMENT=control-trace R281T_FIRST=80 R281T_STILL=64 R281T_OUT=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/t/s-$t-p$p-r{r}.txt bash tools/gpu-lock.sh --shared /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/t/$t-p$p.lock.log tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests -method '*Research281TClampAtTheSideEdge' -parallel none > /dev/null 2>&1)
  done
done
echo t done
