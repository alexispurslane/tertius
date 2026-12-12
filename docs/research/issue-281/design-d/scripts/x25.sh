O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D
for t in "$@"; do echo "== $t"; grep -rhoa "[^<>\"&]*\(far edge\|at roughness 0\.38\|at roughness 0\.25\|roughness 0\.25:\|roughness 0\.38:\|at 0\.25\|at 0\.38\)[^<>\"&]*" $O/classes-$t/*.xml | grep -v "closed form\|Expected" | sort -u; done
