# take.sh <out> [args]: films the boarding at 1920x1080 under the shared GPU lock from the dump tree.
out=$1; shift
cd ${S}/tree
dotnet build src/Tertius.Demo -c Release -v quiet -nologo > ${S}/build.log 2>&1 || exit 1
rm -rf $out
bash ${REPO}/tools/gpu-lock.sh --shared $out.lock src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script ${REPO}/docs/research/issue-237/boarding.json --headless --out $out --size 1920x1080 --exposure -5.043 --in-flight 1 "$@"
