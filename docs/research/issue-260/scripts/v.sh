# v.sh <tree> <name>: the boarding at 1280x720, full picture, as a 60 fps video.
cd $1
dotnet build src/Tertius.Demo -c Release -v quiet -nologo -clp:ErrorsOnly || exit 1
out=$SCRATCH/260/tk/v-$2; rm -rf $out; mkdir -p $out
bash tools/gpu-lock.sh --shared $out/lock.log dotnet src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo.dll --script docs/research/issue-237/boarding.json --headless --out $out --size 1280x720 --in-flight 1 --exposure -5.043 --video $out/board.mkv --fps 60 > $out/run.log 2>&1
echo "$2 exit $? $(ls $out | grep -c png)"
