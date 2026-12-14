set -u
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-a84bb2d5-0bce555f40413e3d/df4fef2b-3fef-4bf8-a8a2-9882c12eff10/scratchpad/i365
cd /home/alexis/.t3/worktrees/tertius/issue-365-globe-cap-shadow-flicker
T=tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests
for el in ${ELEVATIONS:-5 10 20}; do
  export TERTIUS_I365_FRAMES=${FRAMES:-12} TERTIUS_I365_RINGS=${RINGS:-128}
  TERTIUS_I365_OUT=$S/dump-$TAG-el$el.txt TERTIUS_I365_ELEVATION=$el $T -class Tertius.Rendering.Tests.ResearchGlobeCapShadow > $S/dump-$TAG-el$el.log 2>&1
  echo "el $el exit $?"
done
