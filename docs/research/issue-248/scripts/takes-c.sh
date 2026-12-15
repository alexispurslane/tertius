#!/usr/bin/env bash
# Which cone boils (#248): the orbit cut with the trace rays' cone alone (r248-trace, CacheRaySpread = 0) and with the
# cache rays' cone alone (r248-cache, CellSpread = 0), seeds 0 and 37, into films-c.
R=/tmp/claude-1000/r248
D=/home/alexis/.t3/worktrees/tertius
for t in r248-trace r248-cache; do
  cd $D/$t
  DOTNET_PROCESSOR_COUNT=8 nice -n 10 nix develop --command bash tools/demo-publish.sh $R/publish-$t.log > $R/publish-$t.out 2>&1
  echo "publish $t $?" >> $R/takes-c.exit
  mkdir -p content/tertius.demo/bin/assets && rm -rf content/tertius.demo/bin/assets/blue-danube
  cp -al $D/t3-944d4e25-38779b416acb4775/content/tertius.demo/bin/assets/blue-danube content/tertius.demo/bin/assets/blue-danube
done
for seed in 0 37; do
  for b in trace cache; do
    out=$R/films-c/bd-orbit/$b-s$seed; rm -rf $out; mkdir -p $out
    start=$(date +%s)
    ( cd $D/r248-$b && bash tools/gpu-lock.sh --shared $out.lock.log \
      nix develop --command bash -c "TERTIUS_NOISE_SEED=$seed nice -n 10 ./src/Tertius.Demo/bin/publish/Tertius.Demo --script $R/bd-orbit.json --headless --out $out" > $out.log 2>&1 )
    echo "bd-orbit $b s$seed exit $? pngs $(ls $out | grep -c png) $(( $(date +%s) - start )) s" >> $R/takes-c.exit
  done
done
echo done >> $R/takes-c.exit
