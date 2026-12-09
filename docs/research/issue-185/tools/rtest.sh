# rtest.sh <tree> <log> <class pattern>...: build the Rendering tests in Checked and run the classes under the shared GPU lock.
T=$1; L=$2; shift 2
cd $T
nix develop --command bash -c 'dotnet build tests/Tertius.Rendering.Tests -c Checked' > $L.build 2>&1 || { echo buildfail > $L.exit; exit 1; }
args=(); for c in "$@"; do args+=(-class "'$c'"); done
export TERTIUS_VOLUME_REPORT=$L.report; bash $T/tools/gpu-lock.sh --shared $L.lock nix develop --command bash -c "tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests ${args[*]}" > $L 2>&1
echo $? > $L.exit
