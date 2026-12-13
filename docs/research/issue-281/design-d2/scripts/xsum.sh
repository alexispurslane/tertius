# xsum.sh <tag>...: one line per tag and phase with the screening numbers at 0.2 and 0.25.
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2
for t in "$@"; do for f in $O/rep-$t-p*.txt; do
  k=${f##*-p}; k=${k%.txt}
  g() { grep -h "$1" $f | grep -o "$2" | head -1; }
  printf '%-22s p%s ' $t $k
  printf 'walk %s/%s ' "$(grep -h '^dark shard pixels' $f | grep 'roughness 0.20' | awk '{print $4}')" "$(grep -h '^dark shard pixels' $f | grep 'roughness 0.25' | awk '{print $4}')"
  printf 'still %s/%s ' "$(grep -h '^still dark shard' $f | grep 'roughness 0.20' | awk '{print $5}')" "$(grep -h '^still dark shard' $f | grep 'roughness 0.25' | awk '{print $5}')"
  printf 'mottle %s/%s ' "$(grep -h '^fringe mottle' $f | grep 'roughness 0.20' | awk '{print $3}')" "$(grep -h '^fringe mottle' $f | grep 'roughness 0.25' | awk '{print $3}')"
  printf 'foot %s/%s ' "$(grep -h 'foot grain' $f | grep 'roughness 0.20' | awk '{print $4}')" "$(grep -h 'foot grain' $f | grep 'roughness 0.25' | awk '{print $4}')"
  printf 'side %s ' "$(grep -h 'walk at roughness 0.20' $f | awk '{print $7}')"
  printf 'lag %s ' "$(grep -h 'doorway edge lag' $f | awk '{print $4}')"
  printf 'held %s ' "$(grep -h 'held lag' $f | grep 'roughness 0.20' | awk '{print $3}')"
  printf 'edgeerr %s\n' "$(grep -h 'edge error' $f | grep 'roughness 0.20' | awk '{print $6}')"
done; done
