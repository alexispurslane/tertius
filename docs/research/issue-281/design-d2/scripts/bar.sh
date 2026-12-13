# bar.sh <tree> <tag> [what]: the GPU work of the bar for one tree. what holds any of rep, en, f, d (default all):
# rep = the doorway tests over phases 0 1 2; en = pose dumps at walk frames 48, 52, 56 (64 settling frames) per phase
# into 281D2/en/<tag>-p<k>/f<frame>; f = walk HDR frames 0..119 at phase 0 into 281D2/f/<tag>; d = frame 100 and a 256
# frame still into 281D2/d/<tag>. Roughness 0.2 and 0.25 (51, 64).
set -u
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2; P=$(dirname $O)
tree=$1; tag=$2; what=${3:-rep en f d}
for w in $what; do case $w in
rep) bash $O/rep.sh $tree $tag '0 1 2' ;;
en) for k in 0 1 2; do rm -rf $O/en/$tag-p$k; for fr in 48 52 56; do P268_PREROLL=$k P268_SCENE=0 bash $P/pt268/dump.sh $tree $O/en/$tag-p$k/f$fr 51,64 $fr 64; done; done ;;
f) rm -rf $O/f/$tag; P268_FRAMES=0,119 P268_SCENE=0 bash $P/pt268/dump.sh $tree $O/f/$tag 51,64 119 5 ;;
d) rm -rf $O/d/$tag; P268_SCENE=0 bash $P/pt268/dump.sh $tree $O/d/$tag 51,64 100 256 ;;
esac; echo "$tag $w done" >> $O/status.txt; done
