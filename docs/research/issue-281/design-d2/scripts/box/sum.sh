# box/sum.sh <tag> <sigmas list> <phases> <edge phases>: one line per spreadSigmas and phase.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2
for s in $2; do
  for p in $3; do f=$S/rep-bx-$1-s$s-p$p.txt; [ -f $f ] || continue
    echo "s$s p$p: $(grep -h 'mottle\|shard pixels\|foot grain' $f | grep -v still | sed 's/fringe mottle/mot/; s/dark shard pixels/sh/; s/doorway foot grain/foot/; s/ at roughness /@/; s/;.*//' | tr '\n' ' ')"; done
  for p in $4; do f=$S/rep-bxe-$1-s$s-p$p.txt; [ -f $f ] || continue
    echo "s$s e$p: $(grep -h 'walk at\|still at' $f | sed 's/ px, path trace [0-9.]*;/;/; s/, path trace [0-9]*//; s/at roughness //; s/side edge //; s/lamps. halo/halo/' | tr '\n' ' ')"; done
done
