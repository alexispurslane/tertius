# curvesum2.sh [tags...]: per tag (rep-<tag>-p0..2), shards and mottle at 0.2 and 0.25 and the foot grain at 0.2 and 0.25.
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2
pick() { grep -h -E "$1" $O/rep-$2-p$3.txt 2>/dev/null | grep -v still | awk '{print $'"$4"'}' | head -1; }
printf "| Tag | Shards 0.2 | Shards 0.25 | Mottle 0.2 | Mottle 0.25 | Foot 0.2 | Foot 0.25 |\n|---|---|---|---|---|---|---|\n"
for t in "$@"; do
  row="| $t"
  for spec in "^dark shard pixels .* roughness 0.20:4" "^dark shard pixels .* roughness 0.25:4" "^fringe mottle .* roughness 0.20:3" "^fringe mottle .* roughness 0.25:3" "^doorway foot grain .* roughness 0.20:4" "^doorway foot grain .* roughness 0.25:4"; do
    v=""; for k in 0 1 2; do v="$v/$(pick "${spec%:*}" $t $k ${spec##*:})"; done; row="$row | ${v#/}"
  done
  echo "$row |"
done
