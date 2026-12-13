# users.sh <tree> <tag>: the test classes of the mask's other users (contact occlusion, the output dither, the specular
# short-history fix, the mask's own tests) and the committed reference images, through the parallel runner.
cd $1; rm -rf /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/users-$2
TERTIUS_TEST_REPORT=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/users-$2-report.txt python3 -I tools/parallel_tests.py tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests --out /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/users-$2 \
  --class '*.ContactOcclusionRenderTests' --class '*.OutputDitherTests' --class '*.ShortHistoryFixRenderTests' --class '*.BlueNoiseMaskTests' \
  --class '*.Fsr3UpscalerTests' --class '*.ModelRenderTests' --class '*.OutlineRenderTests' --class '*.LitPuffRenderTests' > /tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2/users-$2.log 2>&1
echo "$2 users exit $?"
