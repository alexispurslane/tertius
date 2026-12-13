# v/run.sh: build the tests of the head tree and the VGPR tree with R281V.cs, and write each one's frame hashes.
for t in head vgpr; do
  T=/home/alexis/.t3/worktrees/tertius/ab-281d2-$t; cp /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/v/R281V.cs $T/tests/Tertius.Rendering.Tests/R281V.cs
  bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/build.sh $T v-$t; grep -q "exit 0" /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/logs/build-v-$t.log || { echo "v-$t build failed"; continue; }
  (cd $T && R281V_OUT=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/v/$t bash tools/gpu-lock.sh --shared /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/v/$t.lock.log tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests -method '*Research281VHashes' -parallel none > /dev/null 2>&1)
  rm $T/tests/Tertius.Rendering.Tests/R281V.cs
done
