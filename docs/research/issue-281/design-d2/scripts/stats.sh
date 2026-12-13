# stats.sh: RADV's shader stats of the D2fix and nocore demos on the deck, shader cache off.
for t in D2fix nocore; do
  mkdir -p /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/ab3/stats-$t
  (cd /home/alexis/.t3/worktrees/tertius/ab-281d2-$t && RADV_DEBUG=shaderstats MESA_SHADER_CACHE_DISABLE=true bash tools/gpu-lock.sh --shared /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/ab3/stats-$t.lock.log src/Tertius.Demo/bin/publish/Tertius.Demo --script scripts/temporal-upscale-timing.json --headless --out /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/ab3/stats-$t --size 1920x1080 --video none > /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/ab3/stats-$t.txt 2>&1)
done
echo stats done >> /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/status.txt
