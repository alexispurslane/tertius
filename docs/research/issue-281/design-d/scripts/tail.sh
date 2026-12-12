# tail.sh: on the base tree (whole lobe at 0.2), dump the r51 walk's HDR and resolved ray sample per frame with every
# ray's light (split 0), only the core's (1) and only the tail's (2); then the control's tests and dumps (tag B).
set -u
P=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad
O=$P/281D; T=/home/alexis/.t3/worktrees/tertius/r281D-base
cd $T
G=src/Tertius.Rendering/Shaders/screen_trace.glsl
for s in 1 2 0; do
  sed -i "s/^const int ResearchTailSplit = [0-9];/const int ResearchTailSplit = $s;/" $G
  dotnet build tests/Tertius.Rendering.Tests -c Checked -v quiet -nologo -clp:ErrorsOnly > $O/tail-s$s.build.log 2>&1 || { echo "tail s$s BUILD FAIL" >> $O/status.txt; exit 1; }
  rm -rf $O/tail/s$s
  P281_SAMPLES=1 P268_FRAMES=40,119 P268_SCENE=0 bash $P/pt268/dump.sh $T $O/tail/s$s 51 119 5
  echo "tail s$s done" >> $O/status.txt
done
bash $O/run.sh $T B
