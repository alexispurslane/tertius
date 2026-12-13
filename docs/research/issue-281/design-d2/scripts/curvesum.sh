# curvesum.sh: one row per order and count: walk shards, fringe mottle at 0.2, foot grain at 0.2 and 0.25, phases 0/1/2.
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2
pick() { grep -h -E "$1" $O/rep-$2-p$3.txt 2>/dev/null | grep -v still | awk '{print $'"$4"'}' | head -1; }
printf "| Order | Rays | Walk shards 0.2 | Mottle 0.2 | Foot 0.2 | Foot 0.25 |\n|---|---|---|---|---|---|\n"
for o in cn co; do for n in 32 16 8 4; do
  s=""; m=""; f2=""; f25=""
  for k in 0 1 2; do
    s="$s/$(pick '^dark shard pixels .* roughness 0.20' $o$n $k 4)"
    m="$m/$(pick '^fringe mottle .* roughness 0.20' $o$n $k 3)"
    f2="$f2/$(pick '^doorway foot grain .* roughness 0.20' $o$n $k 4)"
    f25="$f25/$(pick '^doorway foot grain .* roughness 0.25' $o$n $k 4)"
  done
  printf "| %s | %s | %s | %s | %s | %s |\n" $([ $o = cn ] && echo fixed || echo old) $n ${s#/} ${m#/} ${f2#/} ${f25#/}
done; done
