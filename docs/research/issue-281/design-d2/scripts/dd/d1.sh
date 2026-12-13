# d1.sh: the 0.2 mottle's diagnosis on 2dcc9f6b8 (main 5948bfa00, mask v1): the footprint's share of the core (0.25,
# 1.0 against 0.5), its turn frozen per pixel, and its ray count (0, 16 against 32), phases 0 to 2.
for t in fs1 fs025 turn; do bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/build.sh /home/alexis/.t3/worktrees/tertius/g281-$t d1-$t & done; wait
for t in fs1 fs025 turn; do grep -q "exit 0" /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/logs/build-d1-$t.log || echo "BUILD FAIL $t"; done
for t in fs1 fs025 turn; do bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/g281-$t d1-$t "0 1 2" & done
TERTIUS_FOOTPRINT_RAYS=0 bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/t3-61cd857c-3c0c51334e9d7f0e d1-fp0 "0 1 2" &
TERTIUS_FOOTPRINT_RAYS=16 bash /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/rep.sh /home/alexis/.t3/worktrees/tertius/t3-61cd857c-3c0c51334e9d7f0e d1-fp16 "0 1 2" &
wait; echo d1 done
