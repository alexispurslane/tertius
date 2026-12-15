#!/usr/bin/env bash
# The second runner of cone-takes.sh: the Blue Danube orbit cut alone, into films-b, so the first runner's films stay apart.
R=/tmp/claude-1000/r248
D=/home/alexis/.t3/worktrees/tertius
scene=bd-orbit; script=$R/bd-orbit.json
for seed in 0 37 101 211 503; do
  for b in cone point; do
    t=r248-dump; [ $b = point ] && t=r248-point
    out=$R/films-b/$scene/$b-s$seed; rm -rf $out; mkdir -p $out
    start=$(date +%s)
    ( cd $D/$t && bash tools/gpu-lock.sh --shared $out.lock.log \
      nix develop --command bash -c "TERTIUS_NOISE_SEED=$seed nice -n 10 ./src/Tertius.Demo/bin/publish/Tertius.Demo --script $script --headless --out $out" > $out.log 2>&1 )
    echo "$scene $b s$seed exit $? pngs $(ls $out | grep -c png) $(( $(date +%s) - start )) s" >> $R/takes-b.exit
  done
done
echo done >> $R/takes-b.exit
