# b.sh <name> [demo args]: the boarding in view 1 at 1280x720 from the #260 tree, keeping frames 110 to 140.
name=$1; shift
cd /home/alexis/.t3/worktrees/tertius/issue-260-boot-trail
dotnet build src/Tertius.Demo -c Release -v quiet -nologo -clp:ErrorsOnly || exit 1
out=$SCRATCH/260/tk/$name; rm -rf $out; mkdir -p $out
TERTIUS_PROBE_VIEW=1 bash tools/gpu-lock.sh --shared $out/lock.log dotnet src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo.dll --script docs/research/issue-237/boarding.json --headless --out $out --size 1280x720 --in-flight 1 --exposure -5.043 "$@" > $out/run.log 2>&1
echo "$name exit $?"
for f in $out/*.png; do [ -e $f ] || continue; n=$(basename $f .png); i=$((10#${n##*-})); [ $i -ge 110 ] && [ $i -le 140 ] || rm $f; done
ls $out | grep -c png
