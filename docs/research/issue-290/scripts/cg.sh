S=$S
KS="0 1.5 3" bash $S/cse.sh
rm -f $S/cse.exit
cd /home/alexis/.t3/worktrees/tertius/r290-c && R290_CLAMP=2 nix develop --command bash $S/gate.sh /home/alexis/.t3/worktrees/tertius/r290-c c2full 0
cd /home/alexis/.t3/worktrees/tertius/r290-new && nix develop --command bash $S/gate.sh /home/alexis/.t3/worktrees/tertius/r290-new mainfull 0
echo 0 > $S/cg.exit
