S=$S; W=/home/alexis/.t3/worktrees/tertius; cd $W/r290-c
for K in 0 2; do i=0; for k in 0 37 101 211 503; do nix develop --command bash -c "R290_CLAMP=$K P268_PREROLL=$k P268_SCENE=0 bash $S/pt/dump.sh $W/r290-c $S/d/widec$K-p$i 26,51,64 79 256"; i=$((i+1)); done; done
echo 0 > $S/widec.exit
