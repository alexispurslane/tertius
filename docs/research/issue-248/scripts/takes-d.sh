#!/usr/bin/env bash
# Is the metallic map's mip chain the exit cabin's extra light (#248)? r248-mr0: base color by the cone, metallic-roughness at level 0. Exit cabin, seed 0.
R=/tmp/claude-1000/r248
D=/home/alexis/.t3/worktrees/tertius
cd $D/r248-mr0
DOTNET_PROCESSOR_COUNT=8 nice -n 10 nix develop --command bash tools/demo-publish.sh $R/publish-r248-mr0.log > $R/publish-r248-mr0.out 2>&1
echo "publish r248-mr0 $?" >> $R/takes-d.exit
mkdir -p content/tertius.demo/bin/assets && rm -rf content/tertius.demo/bin/assets/blue-danube
cp -al $D/t3-944d4e25-38779b416acb4775/content/tertius.demo/bin/assets/blue-danube content/tertius.demo/bin/assets/blue-danube
for seed in 0; do
  out=$R/films-d/exit-cabin/mr0-s$seed; rm -rf $out; mkdir -p $out
  start=$(date +%s)
  ( bash tools/gpu-lock.sh --shared $out.lock.log \
    nix develop --command bash -c "TERTIUS_NOISE_SEED=$seed nice -n 10 ./src/Tertius.Demo/bin/publish/Tertius.Demo --script $D/issue-248-earth-hit-light/docs/research/issue-256/scripts/exit-cabin.json --headless --out $out" > $out.log 2>&1 )
  echo "exit-cabin mr0 s$seed exit $? pngs $(ls $out | grep -c png) $(( $(date +%s) - start )) s" >> $R/takes-d.exit
done
echo done >> $R/takes-d.exit
