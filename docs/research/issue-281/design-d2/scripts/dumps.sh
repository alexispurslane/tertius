# dumps.sh <tree> <tag> [r255 list]: pose dumps at walk frames 48, 52, 56 (64 settling frames, phase 0) into 281D2/en/<tag>/f<frame>,
# and the walk's HDR frames 0..119 into 281D2/f/<tag>, for each roughness of the list (default 51,64).
set -u
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2; P=$(dirname $O)
tree=$1; tag=$2; rl=${3:-51,64}
rm -rf $O/en/$tag $O/f/$tag
for fr in 48 52 56; do P268_SCENE=0 bash $P/pt268/dump.sh "$tree" $O/en/$tag/f$fr $rl $fr 64; done
P268_FRAMES=0,119 P268_SCENE=0 bash $P/pt268/dump.sh "$tree" $O/f/$tag $rl 119 5
echo "$tag dumps done" >> $O/status.txt
