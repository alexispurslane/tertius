# take3.sh <tree> <script> <out> [args]: films a script at 1920x1080 under the shared GPU lock from a tree.
tree=$1; script=$2; out=$3; shift 3
cd $tree
dotnet build src/Tertius.Demo -c Release -v quiet -nologo > $out.build.log 2>&1 || exit 1
rm -rf $out
bash ${REPO}/tools/gpu-lock.sh --shared $out.lock src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $script --headless --out $out --size 1920x1080 --in-flight 1 "$@"
