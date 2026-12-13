# xcheck.sh <tree> <tag>: Research281XCheck at phases 0 and 1 into 281D2/x/<tag>.
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2
cd $1; mkdir -p $O/x/$2
for k in 0 1; do P300_PREROLL=$k R281X_OUT=$O/x/$2 bash tools/gpu-lock.sh --shared $O/x/$2/lock-p$k.log tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests -method '*Research281XCheck' -parallel none > $O/x/$2/run-p$k.log 2>&1; done
echo "$2 xcheck done" >> $O/status.txt
