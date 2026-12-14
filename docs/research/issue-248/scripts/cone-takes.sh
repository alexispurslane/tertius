#!/usr/bin/env bash
# The cone's trade (#248): main 874dc2a0d's cone reads (tree r248-dump) against point reads (tree r248-point, CellSpread =
# CacheRaySpread = 0), both with the research switch TERTIUS_NOISE_SEED. Films: the deck and the exit cabin (#256's
# scripts) and the Blue Danube cut orbit, pen-release, fetch. Seeds 0, 37, 101, 211 and 503. Auto exposure.
R=/tmp/claude-1000/r248
D=/home/alexis/.t3/worktrees/tertius
SCR=$D/issue-248-earth-hit-light/docs/research/issue-256/scripts
for t in r248-dump r248-point; do
  cd $D/$t
  DOTNET_PROCESSOR_COUNT=8 nice -n 10 nix develop --command bash tools/demo-publish.sh $R/publish-$t.log > $R/publish-$t.out 2>&1
  echo "publish $t $?" >> $R/cone-takes.exit
  mkdir -p content/tertius.demo/bin/assets && rm -rf content/tertius.demo/bin/assets/blue-danube
  cp -al $D/t3-944d4e25-38779b416acb4775/content/tertius.demo/bin/assets/blue-danube content/tertius.demo/bin/assets/blue-danube
done
for scene in deck exit-cabin bd-orbit; do
  script=$SCR/$scene.json; [ $scene = bd-orbit ] && script=$R/bd-orbit.json
  for seed in 0 37 101 211 503; do
    for b in cone point; do
      t=r248-dump; [ $b = point ] && t=r248-point
      out=$R/films/$scene/$b-s$seed; rm -rf $out; mkdir -p $out
      start=$(date +%s)
      ( cd $D/$t && bash tools/gpu-lock.sh --shared $out.lock.log \
        nix develop --command bash -c "TERTIUS_NOISE_SEED=$seed nice -n 10 ./src/Tertius.Demo/bin/publish/Tertius.Demo --script $script --headless --out $out" > $out.log 2>&1 )
      echo "$scene $b s$seed exit $? pngs $(ls $out | grep -c png) $(( $(date +%s) - start )) s" >> $R/cone-takes.exit
    done
  done
done
echo done >> $R/cone-takes.exit
