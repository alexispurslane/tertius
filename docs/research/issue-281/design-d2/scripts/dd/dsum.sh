# dsum.sh <tag>...: per tag, the 0.2/0.25 mottle, walk shards 0.2/0.25/0.3, still shards 0.2, walk side edge 0.1/0.2, door lag, foot 0.2, trail, over phases.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2
g() { for f in $S/rep-$1-p*.txt; do grep -h "$2" $f | head -1 | grep -oE "$3" | head -1; done | tr '\n' '/' | sed 's/\/$//'; }
for t in "$@"; do
 printf "%-10s | mot.2 %s | mot.25 %s | sh.2 %s | sh.25 %s | sh.3 %s | still.2 %s | e.1 %s | e.2 %s | lag %s | foot %s | trail %s\n" $t \
  "$(g $t 'mottle .* 0.20;' '0\.[0-9]{4}')" "$(g $t 'mottle .* 0.25;' '0\.[0-9]{4}')" \
  "$(g $t '^dark shard pixels .* 0.20;' 'pixels [0-9]+' | sed 's/pixels //g')" "$(g $t '^dark shard pixels .* 0.25;' 'pixels [0-9]+' | sed 's/pixels //g')" "$(g $t '^dark shard pixels .* 0.30;' 'pixels [0-9]+' | sed 's/pixels //g')" \
  "$(g $t '^still dark shard pixels .* 0.20;' 'pixels [0-9]+' | sed 's/pixels //g')" \
  "$(g $t 'walk at roughness 0.10' 'edge [0-9.]+' | sed 's/edge //g')" "$(g $t 'walk at roughness 0.20' 'edge [0-9.]+' | sed 's/edge //g')" \
  "$(g $t 'edge lag' '0\.[0-9]{4}')" "$(g $t 'foot grain .* 0.20;' '0\.[0-9]{4}')" "$(g $t 'trail on' '0\.[0-9]{4}')"
done
