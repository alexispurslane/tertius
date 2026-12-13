S=$S; W=/home/alexis/.t3/worktrees/tertius
for n in d0 d1 d2 d3; do (cd $W/r290-$n && nix develop --command bash -c "dotnet build tests/Tertius.Rendering.Tests -c Checked -v quiet -nologo -clp:ErrorsOnly -nodeReuse:false > $S/build-$n.log 2>&1"; echo "build $n $?" >> $S/dg.status) & done; wait
for n in d0 d1 d2 d3; do cd $W/r290-$n; for k in 0 1 2 3 4; do nix develop --command bash -c "P268_PREROLL=$k P268_SCENE=0 bash $S/pt/dump.sh $W/r290-$n $S/d/$n-p$k 26,51,64 79 256"; done; echo "dump $n" >> $S/dg.status; done
echo 0 > $S/dg.exit
