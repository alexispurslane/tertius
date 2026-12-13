S=$S; W=/home/alexis/.t3/worktrees/tertius
for n in d0 d1 d2; do (cd $W/r290-$n && nix develop --command bash -c "dotnet build tests/Tertius.Rendering.Tests -c Checked -v quiet -nologo -clp:ErrorsOnly -nodeReuse:false > $S/build-b$n.log 2>&1") & done; wait
for n in d0 d1 d2; do cd $W/r290-$n; nix develop --command bash -c "P268_PREROLL=0 P268_SCENE=0 bash $S/pt/dump.sh $W/r290-$n $S/d/b$n 26,51,64 79 1024"; done
echo 0 > $S/bd.exit
