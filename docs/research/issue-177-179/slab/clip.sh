#!/usr/bin/env bash
# clip.sh: the walk at main's settled exposure, main and the branch, then main | branch side by side at 60 fps.
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-94b07612-22233faf52bdeb46/122c4d11-f381-4ec7-8c7a-c6d30c26dc5f/scratchpad
O=$S/clip
LOCK=/home/alexis/.t3/worktrees/tertius/t3-94b07612-22233faf52bdeb46/tools/gpu-lock.sh
JS=$S/r171/walk-nodump.json
export TERTIUS_CONTENT_ROOT=/home/alexis/Development/tertius/content
declare -A T=( [main]=/home/alexis/.t3/worktrees/tertius/r177-main [head]=/home/alexis/.t3/worktrees/tertius/t3-94b07612-22233faf52bdeb46 )
cd ${T[main]}
rm -rf $O/auto; mkdir -p $O/auto
bash $LOCK --shared $O/lock.log src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $JS --headless --out $O/auto --video none > $O/auto.log 2>&1
x=$(perl -0ne '@s = /"stops": (\S+?)\s*\}/g; print $s[-1]' $O/auto/exposure.json)
echo "stops $x"
find $O/auto -name '*.png' -delete
for t in main head; do
  cd ${T[$t]}
  rm -rf $O/$t; mkdir -p $O/$t
  bash $LOCK --shared $O/lock.log src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $JS --headless --out $O/$t --exposure $x --video $O/$t.mkv --fps 60 > $O/$t.log 2>&1
  echo "clip $t $?"
done
ffmpeg -y -loglevel error -i $O/main.mkv -i $O/head.mkv -filter_complex "[0:v][1:v]hstack=inputs=2" -c:v libx264 -crf 18 -pix_fmt yuv420p $O/walk-sbs.mp4 && echo sbs ok
find $O/main $O/head -name '*.png' | head -3
