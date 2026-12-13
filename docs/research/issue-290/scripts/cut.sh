S=$S; W=/home/alexis/.t3/worktrees/tertius; T=$W/r290-c; cd $T
true
for K in $KS; do for k in 0 1 2 3 4; do nix develop --command bash -c "R290_CLAMP=$K P268_PREROLL=$k P268_SCENE=0 bash $S/pt/dump.sh $T $S/d/c$K-p$k 26,51,64 79 256"; done; echo "dump $K" >> $S/cut.status; done
echo 0 > $S/cut.exit
