S=$S; W=/home/alexis/.t3/worktrees/tertius; cd $W/r290-d0
i=0; for k in 0 37 101 211 503; do nix develop --command bash -c "P268_PREROLL=$k P268_SCENE=0 bash $S/pt/dump.sh $W/r290-d0 $S/d/wide-p$i 26,51,64 79 256"; i=$((i+1)); done
echo 0 > $S/wide.exit
